using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Steamworks;
using Steamworks.Data;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RatGamePublicMatchmaking
{
    public sealed partial class Plugin
    {
        private readonly Dictionary<ulong, float> publicObservedAt = new Dictionary<ulong, float>();
        private readonly Dictionary<ulong, ActivityListing> activityListings = new Dictionary<ulong, ActivityListing>();
        private string activitySectionSignature = "";
        private float nextActivityPoll, nextNativeActivityRefresh;
        private int retainedRefreshCursor;
        private bool renderingActivity;
        private string activityError = "";

        private void InitializeActivityBrowser() => SteamMatchmaking.OnLobbyDataChanged += ActivityMetadataChanged;
        private void StopActivityBrowser() => SteamMatchmaking.OnLobbyDataChanged -= ActivityMetadataChanged;
        private void ActivityMetadataChanged(Lobby lobby)
        {
            if (publicObservedAt.ContainsKey(lobby.Id))
            {
                publicObservedAt[lobby.Id] = Time.unscaledTime;
                nextActivityPoll = 0;
            }
        }

        private void ClearActivityCache()
        {
            publicObservedAt.Clear(); activityListings.Clear(); activitySectionSignature = "";
        }

        private async Task<Lobby[]?> QueryCommunityLobbies(string build)
        {
            // Steam permits one lobby-list operation globally. Await each real
            // operation before starting the next; RequestLane retains timed-out work.
            Trace("discovery", "Steam activity discovery starting: scoped marker/build filters; slots>=0; max=50.");
            var activity = await SteamLobbyDiscovery.RequestAsync(new LobbyQuery().WithKeyValue(ActivityPolicy.Marker, "1")
                .WithKeyValue("version", build).WithSlotsAvailable(0).WithMaxResults(ActivityPolicy.MaxResultsPerQuery), "activity");
            Trace("discovery", "Steam activity discovery succeeded: " + activity.Length + " results.");
            if (shuttingDown) return Array.Empty<Lobby>();
            Trace("discovery", "Steam legacy discovery starting: scoped waiting/joinable/build filters; slots>=0; max=50.");
            var legacy = await SteamLobbyDiscovery.RequestAsync(new LobbyQuery().WithKeyValue(PublicPolicy.Marker, "1")
                .WithKeyValue(PublicPolicy.StateKey, "waiting").WithKeyValue(PublicPolicy.JoinableKey, "1")
                .WithKeyValue("version", build).WithSlotsAvailable(0).WithMaxResults(ActivityPolicy.MaxResultsPerQuery), "legacy");
            Trace("discovery", "Steam legacy discovery succeeded: " + legacy.Length + " results.");
            return activity.Concat(legacy).ToArray();
        }

        private async Task<bool> RefreshKnownActivity(Lobby lobby)
        {
            var completed = new TaskCompletionSource<bool>();
            Action<Lobby> changed = updated => { if ((ulong)updated.Id == (ulong)lobby.Id) completed.TrySetResult(true); };
            SteamMatchmaking.OnLobbyDataChanged += changed;
            try
            {
                if (!lobby.Refresh()) return false;
                return await Deadline.Wait(completed.Task, TimeSpan.FromSeconds(3), lifetime.Token);
            }
            catch { return false; }
            finally { SteamMatchmaking.OnLobbyDataChanged -= changed; }
        }

        private async Task CollectActivityResults(Lobby[] results, string build, int epoch)
        {
            var accepted = new Dictionary<ulong, Lobby>();
            var observed = new Dictionary<ulong, float>();
            foreach (var lobby in results)
                if (ActivityPolicy.TryRead(ReadPublicSnapshot(lobby), build, out _) && !accepted.ContainsKey(lobby.Id))
                { accepted.Add(lobby.Id, lobby); observed.Add(lobby.Id, Time.unscaledTime); }
            // Steam can omit full lobbies. Refresh only a small bounded set of
            // previously discovered omitted IDs; never fabricate slots/capacity.
            var omitted = publicResults.Where(l => !accepted.ContainsKey(l.Id)).ToArray();
            var refresh = new List<(Lobby Lobby, Task<bool> Result)>();
            for (int i = 0; i < Math.Min(ActivityPolicy.MaxRetainedRefreshes, omitted.Length); i++)
            {
                var lobby = omitted[(retainedRefreshCursor + i) % omitted.Length];
                refresh.Add((lobby, RefreshKnownActivity(lobby)));
            }
            if (omitted.Length > 0) retainedRefreshCursor = (retainedRefreshCursor + refresh.Count) % omitted.Length;
            await Task.WhenAll(refresh.Select(r => r.Result));
            if (!IsCurrent(null, epoch)) return;
            foreach (var item in refresh)
                if (item.Result.Result && ActivityPolicy.TryRead(ReadPublicSnapshot(item.Lobby), build, out _) &&
                    accepted.Count < ActivityPolicy.MaxResultsPerQuery * 2 && !accepted.ContainsKey(item.Lobby.Id))
                { accepted.Add(item.Lobby.Id, item.Lobby); observed.Add(item.Lobby.Id, Time.unscaledTime); }
            publicResults.Clear(); publicResults.AddRange(accepted.Values.OrderBy(l => (ulong)l.Id));
            publicObservedAt.Clear(); foreach (var item in observed) publicObservedAt.Add(item.Key, item.Value);
            nextActivityPoll = 0;
            ReconcileActivity(build);
        }

        private bool ReconcileActivity(string build)
        {
            activityListings.Clear();
            foreach (var lobby in publicResults.ToArray())
            {
                if (!publicObservedAt.TryGetValue(lobby.Id, out float observed) || !ActivityPolicy.Fresh(observed, Time.unscaledTime) ||
                    !ActivityPolicy.TryRead(ReadPublicSnapshot(lobby), build, out var listing))
                { publicResults.Remove(lobby); publicScopes.Remove(lobby.Id); publicObservedAt.Remove(lobby.Id); continue; }
                activityListings[lobby.Id] = listing;
                if (listing.CanJoin && PublicJoinScope.TryCapture(listing.Snapshot, build, out var scope)) publicScopes[lobby.Id] = scope!;
                else publicScopes.Remove(lobby.Id);
            }
            string signature = string.Join(";", publicResults.Select(l => l.Id + ":" + activityListings[l.Id].Waiting));
            bool changed = signature != activitySectionSignature;
            activitySectionSignature = signature;
            if (!publicRefreshInProgress && activityError.Length == 0) UpdateActivitySummary();
            return changed;
        }

        private void UpdateActivitySummary()
        {
            var totals = ActivityTotals.Count(activityListings.Values);
            publicBrowserState = totals.Lobbies + " discovered public lobbies - " + totals.Players + " players\n" +
                "VS " + totals.Versus + " / CO-OP " + totals.Coop + " / Hangout " + totals.Hangout +
                (totals.Legacy > 0 ? " / Unspecified " + totals.Legacy : "") + "\nNearby, same build - refreshes every 30s";
        }

        private void SelectActivity(Lobby lobby)
        {
            try
            {
                if (publicRefreshInProgress || pendingJoin != null || !CanJoin) return;
                if (!TryLiveBuild(out string build, "activity-click") || !publicObservedAt.TryGetValue(lobby.Id, out float at) ||
                    !ActivityPolicy.Fresh(at, Time.unscaledTime) || !ActivityPolicy.TryRead(ReadPublicSnapshot(lobby), build, out var listing) ||
                    !listing.CanJoin || !PublicJoinScope.TryCapture(listing.Snapshot, build, out var scope))
                { SetStatus("This lobby is playing, full or out of date. Refresh before joining."); return; }
                BeginPublicJoin(lobby, scope!); // Existing request/metadata/deferred/owner safeguards remain in force.
            }
            catch
            {
                SetStatus("Lobby metadata is unavailable. Refresh before joining.");
            }
        }

        private void AddActivityLabel(Transform parent, string text, bool heading)
        {
            var label = CopyText(titleUi != null ? titleUi.HostButton.TextMeshPro : browserUi!.RefreshButton.TextMeshPro,
                parent, heading ? "ActivitySection" : "ActivityEmpty", heading ? 26 : 21);
            label.text = text; label.richText = false; label.raycastTarget = false;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.textWrappingMode = TextWrappingModes.Normal;
            var layout = label.GetComponent<LayoutElement>() ?? label.gameObject.AddComponent<LayoutElement>();
            layout.minHeight = layout.preferredHeight = heading ? 42 : 64;
            layout.minWidth = 0; layout.flexibleWidth = 1;
        }

        private void PopulateActivityRows(Transform parent, List<PublicRow> destination)
        {
            ClearRows(parent); destination.Clear();
            foreach (bool waiting in new[] { true, false })
            {
                var rows = publicResults.Where(l => activityListings.TryGetValue(l.Id, out var listing) && listing.Waiting == waiting).ToArray();
                AddActivityLabel(parent, (waiting ? "Open Lobbies" : "In Game") + " (" + rows.Length + ")", true);
                if (rows.Length == 0)
                {
                    string empty = UiPresentation.ActivityEmpty(waiting, publicRefreshInProgress, activityError.Length > 0);
                    if (empty.Length > 0) AddActivityLabel(parent, empty, false);
                }
                foreach (var lobby in rows)
                {
                    var row = Instantiate(PrefabManager.instance.LobbyElementPrefab, parent, false);
                    row.name = "RGPM_ActivityLobby";
                    var size = row.GetComponent<LayoutElement>() ?? row.gameObject.AddComponent<LayoutElement>();
                    size.minHeight = size.preferredHeight = 88;
                    var count = StylePublicRow(row);
                    row.LobbyNameText.fontSize = 24;
                    row.JoinButton.TextMeshPro.enableAutoSizing = true;
                    row.JoinButton.TextMeshPro.fontSizeMin = 18; row.JoinButton.TextMeshPro.fontSizeMax = 30;
                    row.JoinButton.ResetEvents(); row.JoinButton.Clicked += () => SelectActivity(lobby);
                    // Informational In Game/Full buttons remain focusable so controller
                    // users can scroll the whole list. SelectActivity cannot join them.
                    row.JoinButton.SelectableWithController = true;
                    destination.Add(new PublicRow { Element = row, PlayerCount = count, Lobby = lobby });
                }
            }
        }

        private void PaintActivityRows()
        {
            bool navigationChanged = false;
            foreach (var row in nativePublicRows.Concat(titlePublicRows))
            {
                if (row.Element == null || !activityListings.TryGetValue(row.Lobby.Id, out var listing)) continue;
                var button = row.Element.JoinButton;
                bool enabled = CanJoin && pendingJoin == null && !publicRefreshInProgress;
                navigationChanged |= button.ButtonEnabled != enabled;
                EnableButton(button, enabled);
                button.TextMeshPro.text = ActivityPolicy.RowAction(listing, true, pendingJoin != null || publicRefreshInProgress);
                if (!listing.CanJoin) button.TextMeshPro.alpha = 0.5f;
                button.TooltipText = listing.CanJoin ? "Join this open lobby." : listing.Waiting ? "This lobby is full." : "Game in progress. Join when the host returns to an open lobby.";
                row.Element.LobbyNameText.text = UiPresentation.HostName(row.Lobby.GetData("name")) + "\n" + listing.ModeLabel + " - " + listing.StateLabel;
                row.PlayerCount.text = listing.Snapshot.Members + "/" + listing.Snapshot.Capacity;
            }
            if (navigationChanged)
            {
                if (titleUi != null) RebuildNavigation(titleUi);
                if (browserUi != null) RebuildNavigation(browserUi);
            }
        }

        private static ulong SelectedActivityId(List<PublicRow> rows)
        {
            var selected = EventSystem.current?.currentSelectedGameObject;
            if (selected == null) return 0;
            foreach (var row in rows)
                if (row.Element != null && selected.transform.IsChildOf(row.Element.transform)) return row.Lobby.Id;
            return 0;
        }

        private static void RestoreActivitySelection(ulong id, List<PublicRow> rows, CustomButton? fallback)
        {
            if (id == 0 || EventSystem.current == null) return;
            var row = rows.FirstOrDefault(r => (ulong)r.Lobby.Id == id);
            var target = row?.Element != null ? row.Element.JoinButton : fallback;
            if (target != null) EventSystem.current.SetSelectedGameObject(target.gameObject);
        }

        private void UpdatePublicRowStates()
        {
            if (renderingActivity) { PaintActivityRows(); return; }
            if (Time.unscaledTime < nextActivityPoll) return;
            nextActivityPoll = Time.unscaledTime + 0.2f;
            bool buildReady = TryLiveBuild(out string build, "activity-display");
            bool clearVisible = !buildReady && publicResults.Count > 0;
            if (!buildReady) { publicResults.Clear(); publicScopes.Clear(); ClearActivityCache(); }
            bool changed = ReconcileActivity(build) || clearVisible;
            if (changed) RenderAllPublicRows();
            PaintActivityRows();
            bool nativeActive = browserUi != null && GameCanvas.instance != null && GameCanvas.instance.CurrentScreen == browserUi;
            if (nativeActive)
            {
                var scroll = browserUi!.PublicLobbiesParent.GetComponentInParent<ScrollRect>();
                if (scroll != null) KeepActivitySelectionVisible(scroll);
                if (Time.unscaledTime >= nextNativeActivityRefresh && CanJoin && pendingJoin == null && !publicRefreshInProgress && !publicQueries.IsBusy)
                { nextNativeActivityRefresh = Time.unscaledTime + 30; _ = RefreshPublic(null, browserEpoch); }
            }
        }

        private static void KeepActivitySelectionVisible(ScrollRect scroll)
        {
            var selected = EventSystem.current?.currentSelectedGameObject;
            if (selected == null || !selected.transform.IsChildOf(scroll.content)) return;
            var row = selected.GetComponentInParent<LobbyElement>();
            if (row == null) return;
            var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(scroll.viewport, (RectTransform)row.transform);
            var view = scroll.viewport.rect;
            float offset = bounds.max.y > view.yMax ? view.yMax - bounds.max.y : bounds.min.y < view.yMin ? view.yMin - bounds.min.y : 0;
            if (Mathf.Abs(offset) > 0.1f) { scroll.StopMovement(); scroll.content.anchoredPosition += new Vector2(0, offset); }
        }
    }
}
