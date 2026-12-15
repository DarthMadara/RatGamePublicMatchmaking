using System;
using System.Reflection;
using System.Threading.Tasks;
using Steamworks;
using Steamworks.Data;

namespace RatGamePublicMatchmaking
{
    internal static class SteamLobbyDiscovery
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly PropertyInfo Matchmaking = typeof(SteamMatchmaking).GetProperty("Internal",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) ?? throw new MissingMemberException("Steam matchmaking interface is unavailable.");
        private static readonly MethodInfo ApplyFilters = typeof(LobbyQuery).GetMethod("ApplyFilters", Instance,
            null, Type.EmptyTypes, null) ?? throw new MissingMethodException("Steam lobby filter contract changed.");
        private static readonly MethodInfo RequestList = Matchmaking.PropertyType.GetMethod("RequestLobbyList", Instance,
            null, Type.EmptyTypes, null) ?? throw new MissingMethodException("Steam lobby-list request contract changed.");
        private static readonly MethodInfo LobbyByIndex = Matchmaking.PropertyType.GetMethod("GetLobbyByIndex", Instance,
            null, new[] { typeof(int) }, null) ?? throw new MissingMethodException("Steam lobby-list index contract changed.");

        internal static Task<Lobby[]> RequestAsync(LobbyQuery query, string kind)
        {
            if (!SteamClient.IsValid) throw new InvalidOperationException("Steam is not ready for discovery.");
            object matchmaking = Matchmaking.GetValue(null) ?? throw new InvalidOperationException("Steam matchmaking is not initialized.");
            // Reuse the SDK's exact filter application, request handle and callback
            // awaiter. Only its lossy conversion of a successful zero count is bypassed.
            ApplyFilters.Invoke(query, null);
            object call = RequestList.Invoke(matchmaking, null) ?? throw new InvalidOperationException("Steam did not create a lobby-list request.");
            return LobbyListResults.Read(call, index =>
            {
                var id = (SteamId)(LobbyByIndex.Invoke(matchmaking, new object[] { index }) ??
                    throw new InvalidOperationException("Steam lobby-list index is unavailable."));
                if ((ulong)id == 0) throw new InvalidOperationException("Steam returned an invalid lobby-list entry.");
                return new Lobby(id);
            }, ActivityPolicy.MaxResultsPerQuery, kind);
        }
    }
}
