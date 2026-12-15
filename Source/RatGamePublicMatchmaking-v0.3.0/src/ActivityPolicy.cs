using System;
using System.Collections.Generic;

namespace RatGamePublicMatchmaking
{
    internal readonly struct ActivityListing
    {
        internal readonly PublicLobbySnapshot Snapshot;
        internal readonly HostPhase Phase;
        internal readonly string Mode;
        internal readonly bool Legacy;
        internal ActivityListing(PublicLobbySnapshot snapshot, HostPhase phase, string mode, bool legacy)
        { Snapshot = snapshot; Phase = phase; Mode = mode; Legacy = legacy; }
        internal bool Waiting => Phase == HostPhase.Waiting;
        internal bool CanJoin => Waiting && Snapshot.Members < Snapshot.Capacity;
        internal string ModeLabel => Legacy ? "Mode unavailable" : Mode == "vs" ? "VS" : Mode == "coop" ? "CO-OP" : Mode == "hangout" ? "Hangout" : "Mode unavailable";
        internal string StateLabel => Waiting ? "Waiting" : Phase == HostPhase.InGame ? "In Game" :
            Phase == HostPhase.Starting ? "Starting" : "Returning / loading";
    }

    internal static class ActivityPolicy
    {
        internal const string Marker = "ratgame.activity";
        internal const string RecordKey = "ratgame.activity.v3";
        internal const float FreshSeconds = 35;
        internal const int MaxResultsPerQuery = 50;
        internal const int MaxRetainedRefreshes = 8;

        internal static string NativeMode(int mode) => mode == 0 ? "vs" : mode == 1 ? "coop" : mode == 2 ? "hangout" : "";
        internal static bool SupportedMode(string mode) => mode == "vs" || mode == "coop" || mode == "hangout";

        internal static string Record(string publication, HostPhase phase, string mode) =>
            "3|" + publication + "|" + HostPhasePolicy.Metadata(phase) + "|" + mode;

        internal static bool TryRead(PublicLobbySnapshot value, string build, out ActivityListing listing)
        {
            listing = default;
            if (value.Id == 0 || !int.TryParse(build, out int version) || version <= 0 || value.Version != build ||
                value.Members <= 0 || value.Capacity <= 0 || value.Members > value.Capacity ||
                !Guid.TryParseExact(value.Publication, "N", out var generation) || generation == Guid.Empty) return false;
            // A v3 record never downgrades to legacy during publication/withdrawal.
            if (!string.IsNullOrEmpty(value.ActivityRecord) || value.ActivityMarker == "1")
            {
                if (value.ActivityMarker != "1") return false;
                string[] parts = (value.ActivityRecord ?? "").Split('|');
                if (parts.Length != 4 || parts[0] != "3" || parts[1] != value.Publication || parts[2] != value.State ||
                    !SupportedMode(parts[3])) return false;
                HostPhase phase;
                switch (parts[2])
                {
                    case "waiting": phase = HostPhase.Waiting; break;
                    case "starting": phase = HostPhase.Starting; break;
                    case "ingame": phase = HostPhase.InGame; break;
                    case "unknown": phase = HostPhase.Unknown; break;
                    default: return false;
                }
                bool waiting = phase == HostPhase.Waiting;
                if (value.Marker != (waiting ? "1" : "0") || value.Joinable != (waiting ? "1" : "0")) return false;
                listing = new ActivityListing(value, phase, parts[3], false);
                return true;
            }
            if ((!string.IsNullOrEmpty(value.ActivityMarker) && value.ActivityMarker != "0") ||
                value.Marker != "1" || value.State != "waiting" || value.Joinable != "1") return false;
            listing = new ActivityListing(value, HostPhase.Waiting, "", true);
            return true;
        }

        internal static bool ScopeCompatible(PublicLobbySnapshot value, string build) =>
            TryRead(value, build, out var listing) && listing.Waiting;

        internal static bool Fresh(float observed, float now) => observed >= 0 && now >= observed && now - observed <= FreshSeconds;

        internal static string RowAction(ActivityListing listing, bool fresh, bool busy) =>
            !fresh ? "Refresh" : !listing.Waiting ? (listing.Phase == HostPhase.InGame ? "In Game" : "Loading") :
            !listing.CanJoin ? "Full" : busy ? "Please wait" : "Join";
    }

    internal static class CommunityAdmissionPolicy
    {
        // Called only for NEW remote connection/approval, never existing traffic.
        internal static bool Allows(bool optedIn, HostPhase phase, bool nativeInLobby, bool loaded, bool transitioning, bool owner,
            int connected = 0, int capacity = int.MaxValue) =>
            !optedIn || (phase == HostPhase.Waiting && nativeInLobby && loaded && !transitioning && owner &&
                connected >= 0 && capacity > 0 && connected < capacity);
    }

    internal readonly struct ActivityTotals
    {
        internal readonly int Lobbies, Open, InGame, Versus, Coop, Hangout, Legacy;
        internal readonly long Players, HangoutPlayers;
        private ActivityTotals(int lobbies, int open, int inGame, long players, int versus, int coop, int hangout, int legacy, long hangoutPlayers)
        { Lobbies = lobbies; Open = open; InGame = inGame; Players = players; Versus = versus; Coop = coop; Hangout = hangout; Legacy = legacy; HangoutPlayers = hangoutPlayers; }
        internal static ActivityTotals Count(IEnumerable<ActivityListing> listings)
        {
            var seen = new HashSet<ulong>();
            int total = 0, open = 0, playing = 0, versus = 0, coop = 0, hangout = 0, legacy = 0; long players = 0, hangoutPlayers = 0;
            foreach (var listing in listings)
            {
                if (!seen.Add(listing.Snapshot.Id)) continue;
                total++; players += listing.Snapshot.Members;
                if (listing.Waiting) open++; else playing++;
                if (listing.Legacy) legacy++;
                else if (listing.Mode == "vs") versus++;
                else if (listing.Mode == "coop") coop++;
                else if (listing.Mode == "hangout") { hangout++; hangoutPlayers += listing.Snapshot.Members; }
            }
            return new ActivityTotals(total, open, playing, players, versus, coop, hangout, legacy, hangoutPlayers);
        }
    }
}
