using System;
using System.Reflection;
using HarmonyLib;
using Netcode.Transports.Facepunch;
using Steamworks;
using Steamworks.Data;
using Unity.Netcode;
using UnityEngine.SceneManagement;

namespace RatGamePublicMatchmaking
{
    public sealed partial class Plugin
    {
        private string appliedActivityMode = "";
        private static string NativeActivityMode => GameManager.instance == null ? "" :
            ActivityPolicy.NativeMode((int)GameManager.instance.GameModeVar.Value);

        private bool CanAdmitCommunityPeer(ulong? approvingClient = null)
        {
            if (!publicHosting.Value) return true;
            try
            {
                var manager = GameManager.instance;
                bool nativeWaiting = manager != null && manager.IsSpawned && manager.CurrentGameState.Value == GameState.InLobby && NativeActivityMode.Length > 0;
                bool loaded = lobbyLoadConfirmed && manager != null && SceneManager.GetActiveScene().name == manager.LobbyScene;
                bool transition = TransitionScreen.instance == null || TransitionScreen.instance.InTransition ||
                    GameCanvas.instance == null || GameCanvas.instance.ShowLoadingScreen;
                var steam = SteamNetworkManager.instance;
                bool owner = false; int capacity = 0;
                if (steam != null && steam.CurrentLobby.HasValue)
                {
                    var lobby = steam.CurrentLobby.GetValueOrDefault();
                    owner = lobby.IsOwnedBy(SteamClient.SteamId);
                    capacity = lobby.MaxMembers;
                }
                int connected = 0;
                if (NetworkManager.Singleton != null)
                    foreach (ulong client in NetworkManager.Singleton.ConnectedClientsIds)
                        if (!approvingClient.HasValue || client != approvingClient.Value) connected++;
                return CommunityAdmissionPolicy.Allows(publicHosting.Value, hostPhase, nativeWaiting, loaded, transition, owner, connected, capacity);
            }
            catch
            {
                return false; // Unavailable native ownership/capacity never authorizes a public peer.
            }
        }

        internal bool AllowCommunityConnection(FacepunchTransport transport, Connection connection)
        {
            if (!IsModeratedTransport(transport) || !publicHosting.Value || EstablishedCommunityPeer(connection) || CanAdmitCommunityPeer()) return true;
            // Harmony prefix order is unspecified. The existing identity prefix may
            // already have bound this handle before a phase/capacity rejection.
            // A local Steam Close need not emit a local disconnect callback.
            steamConnections.Forget(connection.Id);
            return CloseRejected(transport, connection);
        }

        private static bool EstablishedCommunityPeer(Connection connection)
        {
            try
            {
                var network = NetworkManager.Singleton;
                ulong client = network.GetClientIdFromTransportId(connection.Id);
                return client != network.LocalClientId && network.ConnectedClients.ContainsKey(client) &&
                    network.GetTransportIdFromClientId(client) == connection.Id;
            }
            catch { return false; }
        }

        internal void GuardCommunityApproval(object connectionManager, ulong client, NetworkManager.ConnectionApprovalResponse response)
        {
            var network = ApprovalNetworkField.GetValue(connectionManager) as NetworkManager;
            if (network == null || !network.IsHost || !network.IsListening || client == network.LocalClientId ||
                !(network.NetworkConfig.NetworkTransport is FacepunchTransport transport) || !IsModeratedTransport(transport) ||
                !publicHosting.Value || CanAdmitCommunityPeer(client)) return;
            // Denial only; never turn the existing native/ban rejection into acceptance.
            response.Approved = false;
            response.Reason = "Public lobby is playing, loading or full; join when it is open.";
        }
    }

    [HarmonyPatch(typeof(FacepunchTransport), "Steamworks.ISocketManager.OnConnecting")]
    internal static class CommunityConnectingPatch
    {
        private static bool Prefix(FacepunchTransport __instance, Connection connection) =>
            Plugin.Instance?.AllowCommunityConnection(__instance, connection) ?? true;
    }

    [HarmonyPatch(typeof(FacepunchTransport), "Steamworks.ISocketManager.OnConnected")]
    internal static class CommunityConnectedPatch
    {
        private static bool Prefix(FacepunchTransport __instance, Connection connection) =>
            Plugin.Instance?.AllowCommunityConnection(__instance, connection) ?? true;
    }

    [HarmonyPatch]
    internal static class CommunityApprovalPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(Plugin.ConnectionManagerType, "HandleConnectionApproval",
            new[] { typeof(ulong), typeof(NetworkManager.ConnectionApprovalResponse) }) ??
            throw new MissingMethodException("NGO approval contract changed.");
        private static void Prefix(object __instance, ulong __0, NetworkManager.ConnectionApprovalResponse __1) =>
            Plugin.Instance?.GuardCommunityApproval(__instance, __0, __1);
    }
}
