using System;
using Unity.Netcode;

namespace RatGamePublicMatchmaking
{
    internal static class DecemberContracts
    {
        internal const string SteamBuild = "27255890";
        internal static void Validate()
        {
            if (typeof(GameManager).Module.ModuleVersionId != new Guid("41e0c20f-6116-45da-907e-4980b1e8bd12") ||
                typeof(NetworkManager).Module.ModuleVersionId != new Guid("d7e509b5-e04b-4113-8bc2-a4e185a13053") ||
                (int)GameMode.Versus != 0 || (int)GameMode.Coop != 1 || (int)GameMode.Party != 2)
                throw new NotSupportedException("Public Matchmaking 0.3.0 requires audited Steam build 27255890.");
        }
    }
}
