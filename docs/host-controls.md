# Local host controls

Map and gamemode rotation is available in the [rotation preview](host-rotation.md), with a Next match button and optional automatic advancement after completed matches. Its controlled live validation is still pending.

Included in SGL 0.6.8. Hosting controls use SGL's automatically installed bridge; a separate SGA installation is not required. Automated checks and user testing confirm team assignment, kicking, ban/rejoin enforcement, name display, unban and enabling bots from zero. Other actions still need broader controlled live validation.

## Scope

- Start, restart and end a match.
- Public/private lobby visibility.
- Enable/disable bots and choose a target count where the mode supports live bots.
- Live player roster, actual team assignments and move to spectator.
- Kick, persistent local bans, and ban list/unban.

No live disruptive action is authorized against current human players merely by the implementation request. Validate transport and native discovery read-only first; use a controlled host/bot lobby for gameplay tests. Do not install or enable SGA's host mods as a dependency. Its native API implementations are references, not a command/chat interface for SGL.

## Architecture

The existing bridge already has verified current-instance, local-player, game-state and custom-lobby-leader discovery. Add a separate, bounded host-control transport; final scoreboard/name requests retain priority. Requests carry a fresh runtime, nonce, expiry, current lobby/game-state identity and a selected roster target. The bridge repeats host/context/target checks immediately before calling a fixed allowlist of native operations. Never accept arbitrary Lua, console commands, method names, filesystem paths or raw addresses from the app.

Commands are explicit button actions, serialized, recorded before invocation and not automatically retried after an uncertain result. Responses distinguish requested, verified, rejected and unconfirmed states. Controls are disabled when the required native object/method or host context is unavailable. Game controls and Discord Open/Close remain separate operations.

Use the small read-only context lookup already verified in `hosting.lua`, with cached exact native object discovery when FindFirstOf/FindAllOf expose only class defaults. Avoid restarting the runtime or disturbing a live match during development. General bridge/installer changes still require the game closed. The earlier request-loaded read-only module update is not permission to hot-reload gameplay mutation code.

## Native reference points

Reviewed the SGA master source and its published v2.0.0 lineage on December 10, 2026:

- Lobby start: live leader-owned `PortalWarsUILobbyPlayButtonWidget.RequestStartGame`.
- Restart: authoritative GameMode `RestartGame`; do not invoke multiple restart paths after one succeeds.
- End: experience/game-flow transitions have mode-specific semantics. Never invoke `TransitionToNextExperience` and `RunNextPhase` in the same frame. Do not guess a winner or treat a forced end as a naturally completed stats match.
- Kick: native lobby `KickPlayer`; during a match, the exact remote player controller's `ServerKickForInactivity` closes its connection. Use authoritative GameSession `KickPlayer` only when that RPC is absent. Refuse the local host and bots; check explicit false returns as well as call errors. Do not fall through after an uncertain call, retry automatically, or destroy player actors. The primary RPC uses the game's inactivity reason rather than a custom text reason.
- Visibility: native JoinPolicy public=1/private=2, committed through the lobby configuration UI/API. Active-match changes need an explicit queued state or must remain disabled until lobby return.
- Bots: authoritative `AIF1047BotSpawningComponent`, native spawning options and actual bot count. Unsupported modes stay unavailable.
- Teams: actual team IDs, not display indices or two-team assumptions. Native lobby `AddOrMovePlayerToTeamAsync` uses the selected player/team view models. In-match changes require replication/respawn semantics to be validated.

Sources: [shared native access](https://github.com/Splitgate-Architects/Splitgate-Mods/blob/master/ue4ss/SplitgateMods/shared/sg2_core.lua), [match flow](https://github.com/Splitgate-Architects/Splitgate-Mods/blob/master/ue4ss/SplitgateMods/LobbyHost/Scripts/maps.lua), [players/bots/teams](https://github.com/Splitgate-Architects/Splitgate-Mods/blob/master/ue4ss/SplitgateMods/LobbyHost/Scripts/match_control.lua), [moderation](https://github.com/Splitgate-Architects/Splitgate-Mods/blob/master/ue4ss/SplitgateMods/LobbyHost/Scripts/moderation.lua).

## Identity and statistics

Bans require a stable account ID and are local to the host. Never read the problematic `FUniqueNetIdRepl` as an unverified native struct, or persist a name-only ban. A bounded, current-process join-log reader can establish an EOS ID only from genuine server login records, excluding chat and query-string spoofing; ambiguous/truncated-name collisions stay unavailable. Raw IDs/logs must not be uploaded by this feature. Explain enforcement scope in the UI.

Before an end/restart action, stop and await the active stats collector so the current match becomes interrupted rather than a fabricated completed result. When collection was enabled, rearm a new session at the current log tail before dispatching the native action; otherwise a fast restart can emit the next match boundary before SGL subscribes. A rearm failure withholds the game action. Kick/ban and team operations keep exact-target and local-host protections and never select a different player because a row moved or a display name collided.

## Validation and current limits

The release bundles collector `1.0.3-host-bots`. Local automated checks passed for native Lua operations, command transport, core/save guards, statistics collection and the Hosting/Mods desktop workflows. Fixtures verify exact-target selection across roster reorder/departure, runtime changes, expired/replayed requests, delayed visibility context changes, no double end transition, bot bounds and missing-method handling, stable-account bans/unban/backups, and stats shutdown before ending a match. Kick fixtures cover the controller RPC, absent-method fallback, explicit native rejection, replay protection, delayed exact-target removal verification, still-connected timeouts, and unavailable/changed contexts. SGL waits up to eight seconds using normal read-only Hosting polls; an accepted call alone is not reported as a confirmed removal. Additional kick/ban requests wait for verification. Rendered UI checks cover the player roster and narrow layouts. These fixtures do not invoke live gameplay or post Discord messages.

Visibility and spectator moves are available only in the custom lobby. Other live controls are offered only when the native host snapshot exposes the necessary capability. Bans use an unambiguous account identity from current server connection/login records and are enforced while SGL runs; they are not a game-wide or Discord ban service.

Still required: controlled private bot-lobby tests of start/restart/end, visibility, live bots; further team/spectator coverage and broader mode coverage for ban/rejoin validation. Native methods can have mode-specific semantics, so do not claim all modes verified from synthetic fixtures. Install the bridge with the game closed using normal backups, then test read-only roster/capabilities before mutation.

SGL 0.6.8 includes all bridge modules with no separate SGA host mod dependency. This desktop release requires no cloud-service changes. Local development previews remain under artifacts; users should install the published SGL.zip.

### December 12 kick follow-up

The live status showed "The game rejected the server kick" with the original GameSession-only path. SGA's current moderation implementation identifies `ServerKickForInactivity` as the primary server-side disconnect route. This preview adopts that native route without installing SGA moderation or its destructive actor-removal fallback. The user confirmed team assignment works; the user subsequently confirmed the controller kick works. Ban/rejoin enforcement still needs live verification after the following fix. The active lobby was not modified during development.

### Rejoin identity follow-up

The game can expose a fallback `Player N` name through PlayerState after reconnecting while its own UI still displays the original player name. A name-only account lookup then loses an existing EOS ban. Collector `1.0.2-host-rejoin` includes the exact native `IpConnection_N` object name for each remote player, after checking both directions of the PlayerState/controller/connection relationships. It never reads FUniqueNetIdRepl. SGL links that native connection to the server's anchored `LogNet: AddClientConnection` record and its EOS address; logs alone do not choose the roster target. Missing/conflicting evidence stays unresolved, with no name fallback when native connection evidence is supplied. These identifiers remain local to host controls.

The log reader scans incrementally in bounded chunks from the current process's log instead of retaining only its last 512 KB. It retains early connection records, handles partial lines, and clears identities across process/log changes. A new connection is a new ban-enforcement opportunity, even if the player-state object ID is reused. The kick request also carries its expected native connection, which the bridge checks immediately before acting. Removal verification tracks the same connection rather than just a recycled PlayerState ID. Discord updates do not delay local ban enforcement.

For accidental `Player N` labels, SGL's roster displays the original login name only after exact connection/account resolution. Native actor identity and game data are unchanged. Intentional Anonymous names and anonymous logins are not exposed. The user reported the placeholder only in SGL, so no game-side rename is performed.

Read-only checks on December 12 matched 14 captured remote connections, including the fallback-name player, against authenticated server connection records; bidirectional native ownership was also checked. The temporary discovery wrapper was restored byte-for-byte immediately after each snapshot. No player was kicked or banned by these diagnostics. Automated checks cover reconnects, recycled state IDs, duplicate/conflicting connections, forged chat/client records, unavailable evidence, preserved anonymity, long logs, partial lines, process resets, restored names, and unban. The user subsequently confirmed live ban/rejoin enforcement, name display and unban after the backed-up installation.

Local bans remove a banned account again on the next successful Hosting refresh while SGL runs. They are not an engine-level pre-login deny list; a reconnect can briefly appear before removal.

### Initially disabled bots

The host reported disabled bot controls in a mode that had never enabled bots. Read-only checks showed no live AIF1047BotSpawningComponent, with bEnabled=false in the active GameState's bot options. Native FindBotSpawningComponent(gs, false) returned no component; its second parameter is bOnlyIfAIEnabled, not a create-if-missing flag. Existing SGL/SGA lookup-only behavior cannot enable bots in that state.

Collector `1.0.3-host-bots` adds an explicit creation path to Set bots. Read-only discovery only offers this capability when the current authoritative state has native bot options, no unmanaged bot players, the game's already loaded BP_BotSpawner class/CDO, and reflected Actor AddComponentByClass/GetTransform functions. It does not load SGA or arbitrary assets. A positive target first validates methods and obtains the actor's native transform, updates native bot options, then uses AddComponentByClass with manual attachment and immediate registration. It verifies the returned component's native class and current GameState owner, caches only that exact owner/instance, and reconciles the actual spawned list. A zero target with no component creates nothing. Existing controllers are reused across disable/re-enable, and uncertain creation is not retried by the same request. Existing host/build/context/nonce guards remain in force.

Read-only inspection verified the exact native function parameter metadata, the native transform return, and the game blueprint's AIF1047BotSpawningComponent inheritance. Actor component API reference: [AddComponentByClass](https://dev.epicgames.com/documentation/unreal-engine/API/Runtime/Engine/GameFramework/AActor/AddComponentByClass?application_version=5.5), [GetTransform](https://dev.epicgames.com/documentation/unreal-engine/API/Runtime/Engine/GameFramework/AActor/GetTransform?application_version=5.5). No constructor or bot-spawn method was invoked in the active match during investigation. Diagnostic wrappers were restored immediately and installed files were verified against the original receipt.

Synthetic tests verify read-only discovery, initial creation, no duplicate controller across disable/re-enable, no creation for a zero target, missing native dependencies/transform, replayed failed creation, and rejection of stale/unmanaged controllers. After a backed-up installation and game restart, the user confirmed that enabling bots from an initially disabled match works. Broader mode combinations still need live coverage. No cloud changes are needed.

SGL 0.6.8 promotes this implementation into the signed application update feed. The app remains an unsigned Windows executable. Collector installation still requires Splitgate closed and preserves the normal backup/receipt checks.

### Native bot balance and remembered settings (preview)

Collector `1.2.0-host-balance` exposes the game's **Auto Rebalance** choice alongside **Set bots**. Applying the controls updates the current authoritative GameState's `AIF1047GameOptions_BotSpawning.bAutoRebalance`, reconciles the bot count, and invokes the native `AIF1047BotSpawningComponent.RebalanceBots()` once when balance is enabled. Subsequent player joins/leaves use the game's own balancing behavior; SGL does not run a parallel team-moving loop or move human players. Bot availability, odd player totals and mode rules can prevent exactly equal team sizes.

An accepted Set bots or Disable bots choice is saved in SGL's local `settings.json` as `hostingBots` (`count` and `autoRebalance`). Each newly observed, authoritative hosted match receives one bounded attempt to restore that choice, including matches started through SpinGate rotation. Disabled bots remain disabled in the next match. These preferences survive SGL restarts and override the new match's bot defaults only when the user has previously applied SGL's controls. Saved gamemode files are unchanged. **Use mode defaults** clears the preference for future matches without changing the match in progress.

Restoration waits for supported native bot controls in `Experience.Name.Primary`, skips the temporary pregame spawner, postgame and pending rotation, and uses the same current-process/runtime/lobby/state guards as manual controls. A transient missing snapshot does not reapply the choice. A known lobby return permits a fresh match even when Unreal reuses object names. An uncertain or rejected automatic request is not retried; the host can explicitly use Set bots again. Older collectors keep count-only controls but cannot save this override or claim native balance support.

Read-only inspection verified the native setting and the no-argument `RebalanceBots` function. Synthetic native checks cover balance on/off, exact-once dispatch, missing methods, malformed input and disabling before a spawner exists. Desktop checks cover durable preferences, next-match restoration, disabled state, mode defaults, stale replies, postgame and transient-read/reused-object cases. Private live validation on December 13, 2026 confirmed three bots plus the host balanced 2 vs 2 in TDM. After an automatic rotation into another saved TDM match, pregame kept its own default options, then gameplay automatically restored exactly three bots and 2 vs 2 teams. Disabling bots carried into a KOTH/Abyss match with native `bEnabled=false`, custom bot count enabled and `MaxBots=0`. Use mode defaults removed the local override. Test modes/preset were removed and the original 24 modes and 197 maps were preserved. Controlled human join/leave coverage and broader mode coverage remain; no live human match was modified during development. No cloud-service deployment is required.
