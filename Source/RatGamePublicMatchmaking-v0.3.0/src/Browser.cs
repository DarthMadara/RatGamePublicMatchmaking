using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Steamworks;
using Steamworks.Data;
using UnityEngine;

namespace RatGamePublicMatchmaking
{
    public sealed partial class Plugin
    {
        private readonly RequestLane<Lobby[]?> publicQueries = new RequestLane<Lobby[]?>();
        private readonly RequestLane<bool> friendQueries = new RequestLane<bool>();
        private readonly List<Lobby> publicResults = new List<Lobby>();
        private readonly Dictionary<ulong, PublicJoinScope> publicScopes = new Dictionary<ulong, PublicJoinScope>();
        private Task? screenRefresh;
        private int browserEpoch;
        private float lastQueryAt = -10;
        private bool warnedUi;
        private bool publicRefreshInProgress;

        internal bool IsPublicHost => advertisement?.IsPublic == true && !advertisement.NeedsCleanup &&
            HostReady && hostedLobby?.IsOwner == true;
        internal void InvalidateBrowser() { screenRefresh = null; }

        internal Task RefreshScreen(FindLobbyScreen screen)
        {
            if (screenRefresh != null && !screenRefresh.IsCompleted) return screenRefresh;
            int epoch = browserEpoch;
            screenRefresh = RefreshScreenCore(screen, epoch);
            return screenRefresh;
        }

        private async Task RefreshScreenCore(FindLobbyScreen screen, int epoch)
        {
            if (screen.RefreshButton != null) screen.RefreshButton.ButtonEnabled = false;
            try
            {
                await Task.WhenAll(RefreshFriends(screen, epoch), RefreshPublic(null, epoch));
                if (IsCurrent(screen, epoch)) RenderPublicRows(screen);
            }
            finally
            {
                if (IsCurrent(screen, epoch) && screen.RefreshButton != null)
                    screen.RefreshButton.ButtonEnabled = true;
            }
        }

        private bool IsCurrent(FindLobbyScreen? screen, int epoch) => !shuttingDown &&
            epoch == browserEpoch && (screen == null || screen.gameObject.activeInHierarchy);

        private async Task RefreshFriends(FindLobbyScreen screen, int epoch)
        {
            friendsBrowserState = "Looking for friend lobbies...";
            try
            {
                var manager = SteamNetworkManager.instance;
                if (manager == null || !SteamClient.IsValid)
                    throw new InvalidOperationException("Steam is not ready. Try Refresh after Steam initializes.");
                bool success = await friendQueries.Run(manager.RefreshFriendLobbies, RequestTimeout, lifetime.Token);
                if (!IsCurrent(screen, epoch)) return;
                if (!success) throw new InvalidOperationException("The game's friend-lobby request failed.");
                if (screen.FriendLobbiesParent != null)
                {
                    ClearRows(screen.FriendLobbiesParent);
                    RenderMethod.Invoke(screen, new object[] { screen.FriendLobbiesParent, manager.FriendLobbies });
                }
                friendsBrowserState = manager.FriendLobbies.Count == 0 ? "No friend lobbies found." : "";
                UpdateEmptyLabel(screen);
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                if (IsCurrent(screen, epoch))
                {
                    friendsBrowserState = "Could not refresh friends. Try Refresh.";
                    SetStatus("Friends refresh: " + error.Message);
                }
            }
        }

        private async Task RefreshPublic(FindLobbyScreen? screen, int epoch)
        {
            if (shuttingDown || publicRefreshInProgress || publicQueries.IsBusy || Time.unscaledTime - lastQueryAt < 2) return;
            publicRefreshInProgress = true; activityError = "";
            try
            {
                lastQueryAt = Time.unscaledTime;
                nextTitleRefresh = nextNativeActivityRefresh = lastQueryAt + 30;
                if (!SteamClient.IsValid) throw new InvalidOperationException("Steam is not ready. Try Refresh after Steam initializes.");
                publicBrowserState = "Looking for public lobbies...";
                RenderAllPublicRows();
                if (!TryLiveBuild(out string build, "public-query"))
                    throw new InvalidOperationException("Steam build is unavailable; no unfiltered query was sent.");
                var results = await publicQueries.Run(() => QueryCommunityLobbies(build), RequestTimeout + RequestTimeout, lifetime.Token);
                if (!IsCurrent(null, epoch)) return;
                if (!SteamClient.IsValid) throw new InvalidOperationException("Steam became unavailable.");
                await CollectActivityResults(results ?? throw new InvalidOperationException("Steam returned no discovery response."), build, epoch);
                if (!IsCurrent(null, epoch)) return;
                UpdateActivitySummary();
                SetStatus("Discovered " + activityListings.Count + " public lobbies. Full or distant lobbies may be omitted by Steam.");
                LogDiscoveryProbe(publicResults);
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                if (IsCurrent(null, epoch))
                {
                    publicResults.Clear(); publicScopes.Clear(); ClearActivityCache();
                    activityError = error.Message;
                    Logger.LogWarning("Public discovery failed (" + error.GetType().Name + "): " + error);
                    publicBrowserState = "Could not refresh public lobbies. " + error.Message;
                    SetStatus("Public refresh: " + error.Message);
                    if (screen != null) UpdateEmptyLabel(screen);
                }
            }
            finally
            {
                publicRefreshInProgress = false; nextActivityPoll = 0;
                if (IsCurrent(null, epoch)) RenderAllPublicRows();
            }
        }

        private void RenderAllPublicRows()
        {
            if (renderingActivity) return;
            renderingActivity = true;
            try
            {
                RenderTitleRows();
                if (browserUi != null && browserUi.gameObject.activeInHierarchy && HasPublicParent(browserUi)) RenderPublicRows(browserUi);
            }
            catch (Exception error)
            {
                Logger.LogWarning("Public rows unavailable; F8 remains usable: " + error.Message);
                titlePublicRows.Clear(); nativePublicRows.Clear();
                if (titleScroll != null) ClearRows(titleScroll.content);
                if (browserUi != null && HasPublicParent(browserUi)) ClearRows(browserUi.PublicLobbiesParent);
            }
            finally { renderingActivity = false; }
        }

        private static PublicLobbySnapshot ReadPublicSnapshot(Lobby lobby, bool includeMemberOwner = false) => new PublicLobbySnapshot(
            lobby.Id, includeMemberOwner ? (ulong)lobby.Owner.Id : 0, lobby.GetData(PublicPolicy.Marker), lobby.GetData("version"),
            lobby.GetData(PublicPolicy.PublicationKey), lobby.MemberCount, lobby.MaxMembers,
            lobby.GetData(PublicPolicy.StateKey), lobby.GetData(PublicPolicy.JoinableKey),
            lobby.GetData(ActivityPolicy.Marker), lobby.GetData(ActivityPolicy.RecordKey));

        private static bool Candidate(Lobby lobby, string build) =>
            PublicJoinScope.TryCapture(ReadPublicSnapshot(lobby), build, out _);

        private static bool HasPublicParent(FindLobbyScreen screen)
        {
            var target = screen.PublicLobbiesParent;
            var friends = screen.FriendLobbiesParent;
            return target != null && target.gameObject.activeInHierarchy && target != friends &&
                (friends == null || (!target.IsChildOf(friends) && !friends.IsChildOf(target)));
        }

        private void RenderPublicRows(FindLobbyScreen screen)
        {
            if (!HasPublicParent(screen))
            {
                if (!warnedUi) { warnedUi = true; Logger.LogWarning("Native public parent unavailable; main-menu browser remains available."); }
                return;
            }
            ulong selected = SelectedActivityId(nativePublicRows);
            PopulateActivityRows(screen.PublicLobbiesParent, nativePublicRows);
            PaintActivityRows();
            RebuildNavigation(screen);
            RestoreActivitySelection(selected, nativePublicRows, screen.RefreshButton);
        }

        private static TMPro.TMP_Text StylePublicRow(LobbyElement row)
        {
            foreach (var loc in row.JoinButton.GetComponentsInChildren<MonoBehaviour>(true))
                if (loc.GetType().Name == "LocSetter") { loc.enabled = false; Destroy(loc); }
            var layout = row.GetComponent<UnityEngine.UI.HorizontalLayoutGroup>();
            if (layout != null) layout.childForceExpandWidth = false;
            row.LobbyNameText.richText = false;
            row.LobbyNameText.alignment = TMPro.TextAlignmentOptions.MidlineLeft;
            row.LobbyNameText.overflowMode = TMPro.TextOverflowModes.Ellipsis;
            row.LobbyNameText.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            var hostSize = row.LobbyNameText.GetComponent<UnityEngine.UI.LayoutElement>() ?? row.LobbyNameText.gameObject.AddComponent<UnityEngine.UI.LayoutElement>();
            hostSize.minWidth = hostSize.preferredWidth = 0;
            hostSize.flexibleWidth = 1;
            var count = Instantiate(row.LobbyNameText, row.transform, false);
            count.name = "RGPM_PlayerCount";
            count.alignment = TMPro.TextAlignmentOptions.Center;
            count.raycastTarget = false;
            var countSize = count.GetComponent<UnityEngine.UI.LayoutElement>();
            countSize.minWidth = countSize.preferredWidth = 85;
            countSize.flexibleWidth = 0;
            count.transform.SetSiblingIndex(row.JoinButton.transform.GetSiblingIndex());
            var joinSize = row.JoinButton.GetComponent<UnityEngine.UI.LayoutElement>() ?? row.JoinButton.gameObject.AddComponent<UnityEngine.UI.LayoutElement>();
            joinSize.minWidth = 120;
            joinSize.flexibleWidth = 0;
            return count;
        }

        private void UpdateEmptyLabel(FindLobbyScreen screen)
        {
            if (screen.NoLobbiesText != null)
                screen.NoLobbiesText.gameObject.SetActive(screen != browserUi && publicResults.Count == 0 &&
                    (SteamNetworkManager.instance == null || SteamNetworkManager.instance.FriendLobbies.Count == 0));
            RebuildNavigation(screen);
        }

        private static void ClearRows(Transform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                var child = parent.GetChild(i);
                child.gameObject.SetActive(false);
                child.SetParent(null, false);
                Destroy(child.gameObject);
            }
        }
    }
}
