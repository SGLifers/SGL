# Hosting

The preview puts **Current match** and **Playlist** together. Start, restart or end the current match on the left. Use **Open Lobby**, **Update details**, **Close Lobby** and **Reconnect** to manage the Discord announcement. **Create lobby** appears at the top when you have no lobby. Creating one from SGL announces it and enables stats. Starting it automatically is optional.

- **Players** shows each team and spectators. Select a player to move, spectate, kick or ban them.
- **Lobby settings** contains visibility, bot fill, balancing, automatic kicks and the [global ban list](host-controls.md#global-bans).
- **Collection status** shows the current and last match. See [match participation](#match-participation) for the connection details included in stats.
- **Playlists** lets you copy, delete or restore playlists and edit lists as text.

## Playlists

Choose **Original**, **Quick Play** or your own playlist. **Edit playlist** opens the [playlist editor](host-rotation.md#playlist-editor). **+ New** starts a blank playlist. Each map list links the checked modes to the checked maps. Hover over a mode for details. Switch lists to configure separate pools for different modes. Choose **Save playlist** to apply all lists together. Editing works offline. The game bridge applies the selection when you host.

**Share / browse** opens [Community playlists and My uploads](sharing.md#share-a-playlist). Use **Review selected** to see every map list and check local availability. Importing a playlist saves a separate copy and switches to it. Autoplay turns off until you enable it again.

**Spin** previews a matchup without changing Splitgate. **Re-spin** replaces that preview. **Clear draw** returns to random selection. **Create lobby**, **Next match** and autoplay consume the displayed draw once, or draw if none is queued. Use the copy icons beside a preview to copy either name.

Turn off **Start next match automatically** to have **Next match** and autoplay set the map and gamemode and wait in the lobby. Choose **Start match** to play the current selection. This option defaults to on and is saved separately from the start option for new lobbies.

Only modes linked to maps participate. A mode avoids its most recent half-pool of draws. Maps share a cooldown across overlapping lists. If every map is cooling down, SGL uses the oldest eligible map. A single-item list always works.

Playlists are saved in `%LOCALAPPDATA%/SGL/Hosting/rotations.json`. The previous file is kept as `rotations.json.previous`. Saving resets draw history and disarms autoplay for the session. Recheck the option when ready.

## Gamemode and Map

Gamemode and Map are read-only game-derived labels. The local collector reads the current authoritative world's variant name and loaded map, including verified custom-map titles and the selected Arena Royale zone. Memory is the only source for Hosting labels and announcement details. If it is unavailable or cannot be verified, labels stay unknown; game logs are not a fallback. Unknown map titles stay unknown; the custom-map base world and Arena Royale parent world are never advertised as the actual arena.

An open Discord announcement updates automatically when verified game details change. Identical values do not generate another update. Temporary transitions with no known mode leave the existing card unchanged. A known mode with an unknown map removes the prior map rather than advertising stale information. Update failures use the existing request identities and retry delay. The spinner remains a local suggestion and never changes the announcement to a mode/map that has not loaded in game.

Lobby name and code are also read automatically from your current custom lobby. These read-only values can be selected and copied. Their limits remain 80 characters and six letters/digits.

The preview automatically closes your existing Discord announcement after confirming that you left the lobby or lost ownership. It also handles changing lobbies or a confirmed game exit. Temporary missing memory data does not count as leaving. Keep SGL running and signed in; see [automatic announcement closure](host-controls.md#automatic-announcement-closure-preview) for confirmation and retry behavior.

## Create a lobby (preview)

Open **Play → Custom Games** in Splitgate, sign in to Discord in SGL, then choose **Create lobby** at the top of Hosting. SGL creates **SplitgateLifers** with a fresh map/gamemode draw from the selected playlist, confirms the native lobby, posts its Discord announcement and enables stats. The button and its options disappear while a lobby is open, including when you join someone else's lobby.

Check **Start match automatically** beside Create lobby to start after the announcement is confirmed and stats collection is ready. This choice is saved between SGL sessions; it is off until selected. If creation, announcement or stats preparation fails, SGL shows the error and does not automatically start. An existing game lobby is kept if its announcement fails; use **Open Lobby** to retry the announcement after checking Discord. Creation requires collector `1.8.0-lobby-create` or newer.

## Game controls (preview)

The Hosting tab includes **Game controls**, using SGL's bundled bridge. A separate SGA installation is not needed. SGL installs the bridge automatically when Splitgate is closed; restart the game after a collector update. Controls become available only for your own hosted lobby and supported game build.

- **Start match**, **Restart match** and **End match** call the game's native host controls. Restart/end require confirmation and stop the current stats collection before the action; interrupted matches do not become completed results. When collection was enabled, SGL arms a new session at the log tail before sending the action so a fast restart's next-match boundary is not missed. If rearming fails, the game request is not sent.
- SGL automatically balances new arrivals in team lobbies and active matches. If the newcomer’s team has at least two more people than the smallest team, SGL moves the newcomer. Existing assignments and spectators stay put. Free-for-all skips team balancing. A mid-match move can respawn the newcomer.
- **Shuffle teams between matches**, below **Autoplay playlist after matches**, is enabled by default and saved locally. Before a start requested in SGL, it randomly assigns active human players to evenly sized native teams and verifies the moves. Spectators stay spectating, FFA is skipped and bot filling keeps its existing policy. Starts made directly in Splitgate are unaffected. See [team shuffling](host-rotation.md#shuffle-teams-between-matches-collector-193-preview). Requires collector `1.9.3-native-shuffle`; close Splitgate for automatic installation, then relaunch it.
- **Public / Private** changes visibility from the custom lobby. Close any in-game lobby-settings screen first. Visibility is read back from the game rather than assumed to have changed.
- **Enable bots** in **Lobby settings** fills open player slots and balances bots across teams. An eight-player lobby with three active players gets five bots. Spectators do not count. SGL remembers the switch across matches and restarts. Lobby changes apply when gameplay starts. Supported live matches update immediately.
- Select a player to **Move to team**, **Kick** or **Ban**. Team choices use the actual native teams. Spectator moves are supported in the custom lobby; moving a player between teams during a match respawns them.
- **Ban list** supports unbanning. Bans are local to this PC and enforced while SGL runs. Ban is unavailable until an unambiguous stable account identity has been established from server login records; display names alone never create a ban. Kick/ban cannot target the local host or bots.

Requests are tied to the current lobby/match and exact selected player. SGL does not automatically repeat an uncertain action: refresh the roster/status before deciding whether to try again. Discord **Open Lobby / Close Lobby** manage announcements for an existing game lobby. **Create lobby** combines native creation with announcement and stats setup.

This preview has synthetic native-action, transport and desktop checks. Live start/restart/end, moderation and team changes still require controlled validation; availability does not mean every mode's native behavior has been verified.

## Lobby announcements

SGL connects to the deployed [SGL Discord Bot](https://github.com/SGLifers/SGL-Discord-Bot). Hosts sign in with Discord and must have one of the configured host roles. Announcements target the configured community server and channel. No bot token or AWS credential is stored in the desktop application.

After connection, sign in with Discord. **Create lobby** in the preview posts the announcement as part of creation. For a lobby created in Splitgate, choose **Open Lobby** to announce it. SGL reads its name and six-character code automatically; the displayed values can be selected and copied but are not editable. Detection and changing tabs never create a message. Detected match details update the existing announcement automatically. The code accepts letters or digits and is normalized to uppercase. Names are limited to 80 characters on one line. The bot verifies the SGL session, server membership and configured host role/allowlist before posting to the operator-selected channel.

Choose **Close Lobby** when you finish hosting. The bot edits the original announcement to say the lobby is closed, preserving its name and code. It does not create a second Discord post. These buttons manage announcements; they do not create or close the lobby in Splitgate. Closing remains available during the new-announcement cooldown and does not consume the daily opening limit. The name and code are locked while the lobby is open. Map and gamemode are detected automatically; Update details retries the current detected values. All fields are locked during a request. Close the lobby before changing its name/code or reopening it.

After restarting SGL or signing in, SGL checks the cloud for your most recent open announcement from the last 24 hours. It restores the name, code, gamemode, map and original announcement identity. Detected details, **Update details** and **Close Lobby** target that same message. **Spin** stays local. Reconnecting never posts another message. Use **Reconnect lobby** to retry an unavailable lookup. Other hosts cannot recover or edit your announcement.

The Collect stats preference is cached locally, without credentials, and restored only for the matching cloud announcement. Current game labels are never inferred from the previous Discord card. A remembered checked collection preference resumes subsequent-match collection on reconnect; an explicit opt-out remains off. Signing out or switching accounts cancels client work but does not close messages already received by the service.

Opening is requested through **Create lobby** or **Open Lobby**; reading game details alone cannot create an announcement. Updates target only the already-open announcement identity. An uncertain open delivery requires channel review and cannot be blindly retried outside the service's nonce window.

## Statistics collection

**Collect stats** is checked by default for a new lobby. A successful Open Lobby arms account-bound game-log collection; it waits for the next authoritative match rather than importing a match already in progress. Closing, signing out or switching accounts stops collection. A Close Lobby request stops it immediately, including when the network request fails.

SGL automatically installs or updates the scoreboard collector and its pinned compatible UE4SS runtime when Splitgate is closed. No community mod needs to be enabled first. Installation is idempotent, backed up, and refuses unknown local edits. Running-game changes are deferred until the game closes. It adds one final postgame scoreboard to a local combined match record, continues across successive matches, and skips intermissions. Cloud-enabled builds queue a separate bounded scoreboard observation for supported TDM, FFA, KOTH, Takedown and Arena Royale matches; the original game-log payload stays unchanged. The server maps labeled cells, resolves reviewed Discord aliases and excludes bots. See [scoreboard setup and limitations](scoreboard-local-preview.md).

**Collection status** contains only **Current match** and **Last match**. The last match shows mode, map, time and one concise delivery result. Installation details and the repair action remain in Settings; queue totals and historical diagnostic counts are not shown in Hosting.

## Automatic updates

Automatic updates are on by default. SGL checks at startup and every 30 minutes while open. Verified downloads wait until the game and lobby are closed and all editor/mod changes are saved, then apply without requiring a manual check. Explicitly turning Automatic updates off is respected. Preview/test builds can use `--no-update`.

## Deployment handoff

Deploy/configure the separate bot using its README. It runs on demand through AWS Lambda and Discord REST, without an always-on Gateway connection. It defaults to announcements disabled until the operator configures the bot secret, destination and permitted hosts. Configure the bot token through its local secret-setup script; do not paste it into SGL or chat.

After deployment, use its public `ApiUrl` output:

```powershell
./scripts/configure-hosting.ps1 -ApiUrl https://YOUR_API.execute-api.us-west-2.amazonaws.com
```

The script validates HTTPS and the health response, then writes `src/SGL.Core/Data/hosting-service.json`. Rebuild/publish SGL to connect all hosts. The packaged endpoint is the configured production bot service.

## Verification

Core tests verify pools, compatibility, cooldowns, persistence, lobby validation and the HTTP contract. Desktop checks verify explicit Open/Close actions, detected-detail updates on the same card, local-only spins, update deferral during hosting/gameplay/unsaved edits, locked lobby identity, request retry identity, account/session changes, stale responses, recovery and narrow layout. All use isolated files and mocked HTTP. Existing map/mod/gamemode checks remain required. A real-channel pilot is an operator step after deployment.

## Native lobby identity

Collector `0.9.2-live-hosting-context` reads `GameLobbyVM.LobbyConfig.LobbyCode` and `LobbyName` (or the current player subsystem's `GameLobbyConfigVM`), the same native fields used by [SGA's lobby code display](https://github.com/Splitgate-Architects/Splitgate-Mods/blob/master/ue4ss/SplitgateMods/LobbyHost/Scripts/moderation.lua). It does not install unreleased SGA code or require its display mod. It proves the subsystem's local player belongs to the current game instance and requires a custom lobby with the local player as its leader. A client connected to another host's match is not advertised. Empty, malformed or stale identity remains unavailable; there is no manual or log fallback.

The frontend lobby can supply name/code before a match exists; that does not identify a loaded map or gamemode. Open Lobby stays disabled until a current identity is detected. An already-open announcement keeps its code/name until closed, allowing Close Lobby even after the game exits. Detecting a different lobby does not retarget that announcement or update its match details; closing it reveals the newly detected lobby. Reconnect still restores the original announcement without posting again.

Local Lua, core, statistics and desktop checks cover ownership, leader/client rejection, malformed identity, missing worlds, explicit announcement actions, recovery and different-lobby transitions. Live validation requires installing the updated collector while Splitgate is closed and relaunching it.

### Active-world resolution follow-up

A live December 10 check found the old Hosting path returning unavailable during an active Eden match, while the final-scoreboard reader independently found the correct authoritative world. Hosting now follows SGA's local player/controller to `GameplayStatics.GetGameState` path, using the current game instance as the native world context when no local controller is exposed. It derives the world from that state and verifies `world.GameState` identity before reading the active variant and loaded map. This avoids relying on a Lua `GetWorld` wrapper that can be unavailable. The new regression fixture reproduces a missing Lua GetWorld with a valid engine world context. The final-scoreboard collector and its capture rules are unchanged. Live confirmation is pending collector installation and a fresh read.

The first live 0.9.1 lobby check remained unavailable. The follow-up excludes class-default/template objects from both instance and subsystem discovery, matching SGA's `FindFirstNonDefaultOf` behavior. A regression test supplies valid-looking default objects first and verifies that the live objects are selected. Local hosting reports now retain bounded resolution stages/errors to distinguish missing objects, player membership, leader/config identity and game-state failures. This diagnostic output stays local and does not change the Hosting UI or Discord payload. Version 0.9.2 still requires live validation; passing synthetic checks alone does not establish that the game lookup works.

### Live validation completed

The native helper functions returned only the game-instance class default, even though the real instance existed in the object array. A one-time exact-native-class enumeration now bootstraps the instance and player subsystem; subsequent reads validate and reuse those references. No native hooks or game-memory writes were added. The regression fixture verifies that only one bootstrap scan occurs across successive reads when both class helpers expose defaults.

Live validation on December 10, 2026 confirmed the detected lobby name and six-character code against the host's game UI. After a Splitball match loaded on Foregone Destruction, the native local-player game-state path resolved both labels, the desktop parser retained all four fields, and the existing Discord announcement automatically updated with the same values. Its stored state and actual Discord message were checked read-only. This completes the current preview's frontend lobby and active-match validation; official desktop publication is separate. Custom-map and Arena-zone naming still retain their existing ID/world validation rules.

During this development check, only `hosting.lua` was updated atomically while the game stayed open: `worker.lua` loads that read-only module fresh for each request. Its previous bytes and installation receipt were backed up using the normal restore-compatible journal shape, and the receipt was updated to match. The main collector, runtime, hooks and mod list were unchanged. This does not change the normal installer rule requiring the game closed for general collector/mod updates.

## Match participation

With **Collect stats** enabled, SGL reads successful joins and disconnects from the existing Splitgate log stream. Each completed hosted match uses the first gameplay load as zero and the last round result as its end. A negative offset means a player joined before gameplay. Leaving between rounds counts as a departure. Leaving after the final result does not.

Full participation means the player stayed connected through that window. It does not measure activity or time spent spectating. Late joins, early departures and reconnects count as partial participation. The service can identify the host using the existing postgame scoreboard. Missing or ambiguous evidence leaves participation unknown. Older matches have no participation records.

SGL sends only event types and relative milliseconds with the participant, alongside a full-match flag when known. No network addresses, login identifiers or raw connection lines are sent. This uses no extra in-game polling.
