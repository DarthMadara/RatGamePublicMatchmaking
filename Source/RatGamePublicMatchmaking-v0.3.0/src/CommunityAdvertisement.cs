using System;

namespace RatGamePublicMatchmaking
{
    // Activity stays discoverable, while the legacy waiting marker is a separate
    // permission. A generation record commits state+mode together. Host admission
    // independently checks native state, even if Steam serves an old snapshot.
    internal sealed class CommunityAdvertisement
    {
        private readonly IHostLobby lobby;
        public bool IsPublic { get; private set; }
        public bool NeedsCleanup { get; private set; }
        public string Error { get; private set; } = "";
        internal HostPhase PublishedPhase { get; private set; } = (HostPhase)(-1);
        internal string PublishedMode { get; private set; } = "";

        internal CommunityAdvertisement(IHostLobby lobby) { this.lobby = lobby; }

        public bool Publish(string build, bool nativeFriendsOnly, HostPhase phase, string mode)
        {
            if (!lobby.IsOwner || !int.TryParse(build, out int version) || version <= 0 ||
                phase < HostPhase.Unknown || phase > HostPhase.InGame ||
                !ActivityPolicy.SupportedMode(mode) || (!IsPublic && phase == HostPhase.Unknown) || NeedsCleanup) return false;
            if (IsPublic && PublishedPhase == phase && PublishedMode == mode) return true;
            bool legacyHidden = lobby.SetData(PublicPolicy.Marker, "0");
            bool admissionHidden = lobby.SetData(PublicPolicy.JoinableKey, "0");
            bool activityHidden = lobby.SetData(ActivityPolicy.Marker, "0");
            if (!legacyHidden || !admissionHidden || !activityHidden) return Failed(nativeFriendsOnly);
            string generation = Guid.NewGuid().ToString("N");
            if (!(lobby.SetData("version", build) && lobby.SetData(PublicPolicy.PublicationKey, generation) &&
                lobby.SetData(PublicPolicy.StateKey, HostPhasePolicy.Metadata(phase)) &&
                lobby.SetData(ActivityPolicy.RecordKey, ActivityPolicy.Record(generation, phase, mode)) && lobby.SetPublic()))
                return Failed(nativeFriendsOnly);
            IsPublic = true;
            if (!lobby.SetJoinable(true)) return Failed(nativeFriendsOnly);
            if (phase == HostPhase.Waiting && !(lobby.SetData(PublicPolicy.JoinableKey, "1") && lobby.SetData(PublicPolicy.Marker, "1")))
                return Failed(nativeFriendsOnly);
            if (!lobby.SetData(ActivityPolicy.Marker, "1")) return Failed(nativeFriendsOnly);
            PublishedPhase = phase; PublishedMode = mode; Error = "";
            return true;
        }

        private bool Failed(bool friendsOnly)
        {
            lobby.SetJoinable(false);
            Withdraw(friendsOnly);
            NeedsCleanup = true; // Retry cleanup before any attempted republication.
            Error = "Steam refused activity publication; listing/admission cleanup will retry.";
            return false;
        }

        public bool PrepareNativeChange()
        {
            if (!lobby.IsOwner) return false;
            bool legacy = lobby.SetData(PublicPolicy.Marker, "0");
            lobby.SetData(PublicPolicy.JoinableKey, "0");
            bool activity = lobby.SetData(ActivityPolicy.Marker, "0");
            bool closed = lobby.SetJoinable(false);
            NeedsCleanup = true;
            if ((legacy && activity) || closed) { IsPublic = false; return true; }
            Error = "Steam refused listing withdrawal and admission closure; visibility change stopped.";
            return false;
        }

        public bool Withdraw(bool friendsOnly, string state = "unknown")
        {
            if (!lobby.IsOwner) return false;
            NeedsCleanup = true;
            bool legacy = lobby.SetData(PublicPolicy.Marker, "0");
            bool admission = lobby.SetData(PublicPolicy.JoinableKey, "0");
            bool activity = lobby.SetData(ActivityPolicy.Marker, "0");
            if (!legacy || !admission || !activity)
            {
                lobby.SetJoinable(false);
                Error = "Activity withdrawal failed; Steam admission closed until cleanup succeeds.";
                return false;
            }
            IsPublic = false;
            if (!(lobby.SetData(PublicPolicy.StateKey, state) && lobby.SetNative(friendsOnly) && lobby.SetJoinable(true)))
            {
                lobby.SetJoinable(false);
                Error = "Native visibility restoration failed; cleanup will retry.";
                return false;
            }
            NeedsCleanup = false; PublishedPhase = (HostPhase)(-1); PublishedMode = ""; Error = "";
            return true;
        }
    }
}
