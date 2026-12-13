# SGL 0.6.8

Host and manage your lobby from SGL, with automatic stats setup and live game details.

## Hosting

- Detect lobby name, lobby code, gamemode and map from current game memory. Open Lobby and Close Lobby control the Discord announcement; match details update the same message automatically.
- Start, restart and end hosted matches; move players between actual teams; change public/private visibility from the custom lobby.
- Set or disable live bots, including enabling bots in a match that started with bots disabled.
- Kick players, maintain a local ban list and unban players. Banned accounts are recognized across reconnects using native connections and server EOS evidence. Accidental Player N names display their original game names in SGL.
- Verify removal against the current roster instead of reporting a successful kick from a native call alone. Bans are enforced while SGL runs; a reconnect can appear briefly before removal. Visibility and spectator moves require returning to the custom lobby.

## Statistics and updates

- Automatically install/update the bundled collector and compatible runtime while Splitgate is closed, with backups. Settings retains Repair stats setup for troubleshooting.
- Show current and last match status without the earlier diagnostic clutter.
- Capture Gun Game kills from verified native counters when its scoreboard omits kills. Keep unknown historical values unknown.
- Prevent older receipt polling from delaying newly queued match uploads. Existing observations retain their original IDs and bytes.
- Enable automatic updates by default. Verified updates wait for the game/lobby to close and edits to be saved; an explicit opt-out is respected.

## Mods

- Support the published Splitgate Reborn package layout, shared runtime/configuration, and migration from earlier packages. Discover new modules from published stable releases only.
- Keep unrelated mods and settings intact and back up installation/configuration changes.

## Installation

Existing SGL installations receive the release through the signed automatic-update feed. For manual installation, download and extract **SGL.zip** and run **SGL.exe** from its own folder. The Windows executable remains unsigned. Follow the [setup guide](https://sglifers.github.io/SGL/) if Windows blocks it.

Close Splitgate once after updating so SGL can prepare collector `1.0.3-host-bots`, then launch the game again. No separate SGA host-control mod is required. Unknown local mod edits are preserved and reported for repair rather than overwritten.

## Validation

Live user testing confirmed lobby detection/announcements, team assignment, kicking, ban/rejoin enforcement, name display, unban, and enabling bots from an initially disabled match. Gun Game kill capture and cloud publication were verified against in-game counts. The release workflow runs native Lua, statistics, core/history, gamemode, Mods/Hosting desktop and pinned-runtime checks in isolated folders. Start/restart/end, visibility and broader mode combinations still have less live coverage than the confirmed paths; unsupported capabilities stay unavailable.
