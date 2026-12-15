# Public Matchmaking v0.3.0 — Stable

By **Madara**. Unofficial community mod; no Sokpop endorsement. MIT licensed.

Public lobby hosting/discovery, nearby Community Activity, Hangout-aware activity,
native UI integration and host-local Kick/Ban/Unban moderation. Public Hosting
defaults OFF and is an explicit host choice. Native game mechanics are retained.
This mod is independently installable and does not require Rat Speak. Each PC
that wants these additional browser/hosting controls installs Public Matchmaking.

## Compatibility and installation

SUPPORTED ENVIRONMENT
Rat Game on Windows x64, Steam build 27255890. Tested loader: BepInEx 5.4.23.5
(x64, Mono). The game's Unity version is 6000.2.6f1. Use the exact supported game
build; compatibility guards deliberately refuse unknown native assemblies/builds.
BepInEx, Harmony and all game/Unity/Dissonance/FMOD assemblies are external
prerequisites. They are not bundled. BepInEx 6, other operating systems, other
Steam builds, modified native assemblies and other mod combinations are unverified.
Official loader project: https://github.com/BepInEx/BepInEx

With the game closed, extract `PublicMatchmaking-0.3.0.zip` into the game folder. Replace only this mod's DLL; keep configurations and bans. Back up old DLLs outside `BepInEx/plugins`. Do not install duplicate private builds. See the included install/configuration/uninstall instructions.

## Defaults and upgrade notes

CONFIGURATION AND TROUBLESHOOTING
BepInEx/config/local.ratgame.publicmatchmaking.cfg is created/read by the mod.
New-install defaults:
 [Hosting]
 PublicHosting = false
 [Diagnostics]
 Detailed = false
 NativeUiTools = false
Use the in-game Public Hosting control to opt in for your hosted lobby. Native
visibility selection and explicit Off retain the existing withdrawal behavior.
F8 opens the optional diagnostics panel. Detailed=true enables local build,
host/discovery/join tracing. NativeUiTools enables development hierarchy/command
tools; leave it false for ordinary play. Errors and essential status messages
remain available with Detailed=false. Turn detailed options off after diagnosis.
Close the game before editing files. Existing saved settings are retained on
upgrade, including PublicHosting=true; new defaults do not reset user choices.
Host bans remain at BepInEx/config/local.ratgame.publicmatchmaking/bans.v1.xml
and its .bak backup. Use the existing host Kick/Ban/Unban controls. Keep both ban
files and the configuration private. Never replace them with another user's data.
For support provide build/mod versions and redacted logs, not a complete private
configuration/ban directory. BepInEx log locations/settings depend on your loader.

SUPPORTED PAIR / PRIVATE-CANDIDATE UPGRADE
The supported public pair is Public Matchmaking 0.3.0 + Rat Speak 0.1.0.
Rat Speak 0.1.0 also accepts the exact audited PM dev.5 assembly. Unknown PM
assemblies are refused. Old Rat Speak dev.4 does not recognize rebuilt PM 0.3.0;
when upgrading both mods, replace both DLLs with the game closed before launching.
Do not disable or patch out guards. These ZIPs do not bundle or require each
other. Existing protocol, matchmaking/Community Activity/Hangout/moderation,
voice policies and local ban/config formats are preserved.

## Changes and validation

Public Matchmaking 0.3.0 - Stable
Author: Madara. MIT license. Steam build 27255890.

Promoted from the author's successfully live-tested dev.5 candidate.
Gameplay implementations, protocols, compatibility guards and safety cleanup
are frozen. Updated production versions/author/release metadata and sanitized
debug paths. Detailed diagnostics default OFF; troubleshooting options remain.
Retains tested matchmaking, Community Activity, Hangout, native UI, local
moderation, backward metadata compatibility and Steam-build refusal behavior.

VALIDATION SCOPE
The author reports successful two-player live multiplayer testing on Steam build
27255890 with Public Matchmaking dev.5 and Rat Speak dev.4, including combined
operation and Rat Speak replacement with both host-Chef and remote-Chef roles.
These public rebuilds freeze those gameplay implementations. Changes are release
metadata, opt-in diagnostic logging, and the exact PM release identity added to
Rat Speak's existing compatibility guard. Final regression, native patch
initialization and coexistence checks were performed offline on these rebuilds;
the public rebuilds have not had a separate live multiplayer session.

## Known limitations and unverified scenarios

PUBLIC MATCHMAKING LIMITATIONS
Community Activity reports nearby, same-build Steam-discovered lobbies and their
human membership; it is not a global online-player census. Queries are scoped,
limited (up to 50 results per query) and refreshed periodically (about 30 seconds).
Listings can become stale; joinability is rechecked. Active/full rows are
informational rather than a promise that a new player may join. Steam discovery
and native join callbacks can be delayed. A callback that never settles may
require a normal game restart; overlapping requests are not forced as recovery.
Text added by the mod uses English fallback. Bans are local to the host, not a
global ban service. Three-peer moderation isolation, ban persistence/rejoin and
unban across restart, adversarial identities, concurrent last-slot joins, genuine
foreign-build peers, mixed-mode concurrent hosts and failure injection still need
dedicated live coverage beyond the reported session. Private/friend mode behavior
is retained, but discovery withdrawal is not a guarantee that no prior lobby
metadata remains cached or that someone cannot observe your Steam presence.

REMAINING MULTIPLAYER COVERAGE
The reported two-player tests do not establish exhaustive coverage of: three or
more peers; multiple simultaneous remote speakers/Chefs; reconnects, host loss,
role/death/spectator handoffs at every transition; long sessions; packet loss,
latency/network recovery; Steam outages; all maps/themes/modes/locales/resolutions;
all native invites and stock-client permutations; or unrelated mod combinations.
Expanded Lobbies, Multi-Chef and NPC/Robo Rats combinations are unverified.
Offline models/native checks are not live acceptance for these cases.

## License and disclosure

AI USAGE DISCLOSURE
Madara is the author of this unofficial community mod. OpenAI Codex assisted
programming, compatibility analysis, debugging, testing and documentation.
No AI-generated artwork or third-party asset packs are included. Native game
UI and audio are provided by the installed game and are not redistributed.
This mod is not endorsed by Sokpop. The MIT license covers this mod's code and
documentation, not Rat Game, Unity, BepInEx or other third-party components.

Asset: `PublicMatchmaking-0.3.0.zip`

SHA256: `E7BF4E2D11FEA06900A6FB48768A65C20F31482C1F5BFE69C9A7E37264DE3DCB`

No game assets, loader dependencies, logs, configs, bans, source, symbols or executables besides the required mod DLL are bundled.


Source code and build instructions: [BUILDING.md](BUILDING.md).
