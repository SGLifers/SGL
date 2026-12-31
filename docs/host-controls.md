# Local host controls

Map and gamemode rotation is available in the [rotation preview](host-rotation.md), with a Next match button and optional automatic advancement after completed matches. Its controlled live validation is still pending.

Included in SGL 0.6.8. Hosting controls use SGL's automatically installed bridge; a separate SGA installation is not required. Automated checks and user testing confirm team assignment, kicking, ban/rejoin enforcement, name display, unban and enabling bots from zero. Other actions still need broader controlled live validation.

## Scope

- Start, restart and end a match.
- Public/private lobby visibility.
- Enable or disable bots. SGL fills open player slots in supported matches and balances teams automatically.
- Live player roster, actual team assignments and move to spectator.
- Kick for this lobby or manage the [global ban list](#global-bans).

No live disruptive action is authorized against current human players merely by the implementation request. Validate transport and native discovery read-only first; use a controlled host/bot lobby for gameplay tests. Do not install or enable SGA's host mods as a dependency. Its native API implementations are references, not a command/chat interface for SGL.

## Architecture

The existing bridge already has verified current-instance, local-player, game-state and custom-lobby-leader discovery. Add a separate, bounded host-control transport; final scoreboard/name requests retain priority. Requests carry a fresh runtime, nonce, expiry, current lobby/game-state identity and a selected roster target. The bridge repeats host/context/target checks immediately before calling a fixed allowlist of native operations. Never accept arbitrary Lua, console commands, method names, filesystem paths or raw addresses from the app.

Commands are explicit button actions, serialized, recorded before invocation and not automatically retried after an uncertain result. Responses distinguish requested, verified, rejected and unconfirmed states. Controls are disabled when the required native object/method or host context is unavailable. Create lobby also announces the confirmed lobby and enables stats; other game controls and Discord Open/Close remain separate operations.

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

Global bans require a stable account ID. Never read the problematic `FUniqueNetIdRepl` as an unverified native struct, or persist a name-only ban. A bounded, current-process join-log reader can establish an EOS ID only from genuine server login records, excluding chat and query-string spoofing; ambiguous/truncated-name collisions stay unavailable. Raw IDs/logs must not be uploaded by this feature. Explain enforcement scope in the UI.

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

The log reader scans incrementally in bounded chunks from the current process's log instead of retaining only its last 512 KB. It retains early connection records, handles partial lines, and clears identities across process/log changes. A new connection is a new ban-enforcement opportunity, even if the player-state object ID is reused. The kick request also carries its expected native connection, which the bridge checks immediately before acting. Removal verification tracks the same connection rather than just a recycled PlayerState ID. Discord announcement updates run independently of ban enforcement.

For accidental `Player N` labels, SGL's roster displays the original login name only after exact connection/account resolution. Native actor identity and game data are unchanged. Intentional Anonymous names and anonymous logins are not exposed. The user reported the placeholder only in SGL, so no game-side rename is performed.

Read-only checks on December 12 matched 14 captured remote connections, including the fallback-name player, against authenticated server connection records; bidirectional native ownership was also checked. The temporary discovery wrapper was restored byte-for-byte immediately after each snapshot. No player was kicked or banned by these diagnostics. Automated checks cover reconnects, recycled state IDs, duplicate/conflicting connections, forged chat/client records, unavailable evidence, preserved anonymity, long logs, partial lines, process resets, restored names, and unban. The user subsequently confirmed live ban/rejoin enforcement, name display and unban after the backed-up installation.

## Global bans

Any host authorized to announce lobbies in the configured Discord server can manage global bans. Select a remote player, optionally enter a reason, choose **Global ban** and confirm. Other authorized hosts can see the display name, reason, date and a short account fingerprint. Use **Kick** for a one-time removal.

Open **Hosting → Lobby settings → Global ban list** and choose **Refresh** to sync immediately. Select an entry and confirm **Unban selected** to remove it for everyone. If another host has changed the list, refresh and review before trying again.

While hosting, signed-in SGL clients check for changes about once a minute. They remove matching accounts once the host can identify them in the roster, so a reconnect can briefly appear. A temporary network failure leaves the last list active for at most two minutes from the last successful sync. Signing out or losing permission clears it. Offline hosts and older versions cannot enforce the global list.

The list starts empty. SGL no longer reads or writes the old local `Hosting/bans.json` and never imports it. Only a fingerprint of the verified game account is sent with the display name and reason. No Discord ban is applied. Automatic kicks never create global bans.

### Initially disabled bots

The host reported disabled bot controls in a mode that had never enabled bots. Read-only checks showed no live AIF1047BotSpawningComponent, with bEnabled=false in the active GameState's bot options. Native FindBotSpawningComponent(gs, false) returned no component; its second parameter is bOnlyIfAIEnabled, not a create-if-missing flag. Existing SGL/SGA lookup-only behavior cannot enable bots in that state.

Collector `1.0.3-host-bots` adds an explicit creation path to Set bots. Read-only discovery only offers this capability when the current authoritative state has native bot options, no unmanaged bot players, the game's already loaded BP_BotSpawner class/CDO, and reflected Actor AddComponentByClass/GetTransform functions. It does not load SGA or arbitrary assets. A positive target first validates methods and obtains the actor's native transform, updates native bot options, then uses AddComponentByClass with manual attachment and immediate registration. It verifies the returned component's native class and current GameState owner, caches only that exact owner/instance, and reconciles the actual spawned list. A zero target with no component creates nothing. Existing controllers are reused across disable/re-enable, and uncertain creation is not retried by the same request. Existing host/build/context/nonce guards remain in force.

Read-only inspection verified the exact native function parameter metadata, the native transform return, and the game blueprint's AIF1047BotSpawningComponent inheritance. Actor component API reference: [AddComponentByClass](https://dev.epicgames.com/documentation/unreal-engine/API/Runtime/Engine/GameFramework/AActor/AddComponentByClass?application_version=5.5), [GetTransform](https://dev.epicgames.com/documentation/unreal-engine/API/Runtime/Engine/GameFramework/AActor/GetTransform?application_version=5.5). No constructor or bot-spawn method was invoked in the active match during investigation. Diagnostic wrappers were restored immediately and installed files were verified against the original receipt.

Synthetic tests verify read-only discovery, initial creation, no duplicate controller across disable/re-enable, no creation for a zero target, missing native dependencies/transform, replayed failed creation, and rejection of stale/unmanaged controllers. After a backed-up installation and game restart, the user confirmed that enabling bots from an initially disabled match works. Broader mode combinations still need live coverage. No cloud changes are needed.

SGL 0.6.8 promotes this implementation into the signed application update feed. The app remains an unsigned Windows executable. Collector installation still requires Splitgate closed and preserves the normal backup/receipt checks.

### Automatic team balance and lobby size (preview)

Collector `1.9.6-lobby-bots` supports **Enable bots** in **Hosting → Lobby settings**. SGL saves the switch locally as `hostingBots.enabled`. A positive target from an older preview means enabled and zero means disabled. Until the first choice, SGL follows the mode’s existing bots. Saved gamemode files stay unchanged.

The bridge reads `LobbyConfig.MaxPlayerCount` and the active human roster again when applying the switch. It requests `max(0, MaxPlayerCount - activeHumans)` bots. Spectators take no player slots. If the capacity is missing or outside 1–64, SGL waits for a valid size before filling. Disabling bots works without a known size. An older collector needs a game restart after installation.

SGL restores the switch at the start of gameplay and checks for changes on roster events. The game’s native auto-rebalance runs when filling slots. SGL verifies the team sizes and moves managed bots where needed. Mode limits may prevent a complete fill. A full lobby of humans needs zero bots and retains the enabled preference for the next departure.

In team games, SGL places new arrivals on the smallest team if moving them improves the human balance. Only new arrivals are eligible. This works independently of the bot switch and preserves manual assignments. Spectators and free-for-all matches are excluded.

### Event-triggered active-match reads (preview)

Collector `1.4.0-host-events` and its matching desktop preview stop periodic full Hosting snapshots once memory reports `Experience.Name.Primary`. A Windows file-change watcher tails only new game-log bytes and recognizes anchored experience-load, map-load, connection-add/join and connection-close records. These are invalidation notifications only: map/mode/lobby labels, roster, host authority and command targets still come from fresh native memory. Ordinary medals, firing effects, network chatter and actor-channel closes do not request snapshots. Old events are not replayed on startup.

Real match transitions and explicit host actions allow a bounded eight-second settling window; active-match roster notifications use a coalesced roster-only read. pending removals/rotation and pregame/postgame can still poll. Otherwise an unchanged active match sends no full Hosting snapshot; the ownership/phase check described below is narrow. The three-second app timer still services disk notifications, process liveness and local stats UI; the bridge's asynchronous command-file check also remains, without reading game objects in the absence of requests. Full scoreboard collection remains tied to existing postgame boundaries. No new native hooks are registered.

The current zero-kill rule does not request activity samples or final XP. It reads final Kills only in postgame. Supplemental roster/final-kills responses retain labels only when process/runtime/instance/lobby/state context matches the last full memory snapshot.

File notification overflow, truncation or replacement requests a bounded current-memory resynchronization and suppresses the current match's automatic-kick rule because participation continuity is uncertain. If the log cannot be watched/read, Hosting reports that automatic notifications are unavailable and offers manual **Refresh players**, without silently restoring continuous full reads during gameplay. Changes made by other tools that produce no recognized event require manual refresh. Live transition/rejoin testing and an FPS/frame-time comparison remain necessary; synthetic checks do not establish a measured performance improvement.

### Bot team sizes after count and membership changes (preview)

Collector `1.5.1-host-bot-teams` verifies team sizes after adding/removing bots and calling the native rebalance function. For a verified team layout, it plans moves from larger teams to smaller teams using only bots whose exact controller or PlayerState occurs in the current owned spawner's `SpawnedBotList`, with a bidirectional controller/PlayerState check. Every selected bot's pawn/controller dependencies are validated before the first move. Human players, spectators and unmatched controllers are never selected. Living bots use the existing team-change/respawn path; dead or unspawned bots change team without being revived. FFA skips team balancing. The combined player target is unchanged: team sizes become equal, or differ by one for odd totals, whenever the available bots allow that. A larger human-only stack can prevent equality; SGL does not move humans or exceed the target to hide that constraint.

The remembered policy now tracks active human identities and team assignments, so team moves and Spectators → team transitions trigger reconciliation even when the total human count is unchanged. An accepted adjustment may receive at most two follow-ups within ten seconds, requiring new native bot-roster evidence and a remaining correctable imbalance/count mismatch. Unchanged snapshots and rejected/uncertain actions are not retried. These checks use the existing event-triggered settling reads and do not add continuous active-match polling. Fixtures reproduce Alpha → Spectators → Alpha with removal from the smaller team and verify the resulting 4 vs 4; tests also cover 3-team/odd totals, FFA, unmanaged controllers, preserved dead-bot state, human stacking, changed-team detection and bounded follow-ups. Live validation of this revised balancing path remains pending.

### Team roster tables and spectators (preview)

The Hosting roster now shows one table per native team plus a Spectators table, including empty groups. FFA has exactly **Game** and **Spectators** tables. Two-team, three-team, other multi-team and Arena Royale squads retain their distinct team identities; team count is never used to infer FFA. Cards use two columns when space allows and stack at narrower widths. Selection is shared across all tables and follows the same native player/connection across roster refreshes and team changes; a departing or reconnected identity clears the selection.

Collector `1.5.0-host-roster` reads the current world's native scoreboard **layout metadata** (`bIsFreeForAll`, team IDs and team display names) during full event-triggered snapshots, without reading scoreboard statistic columns. Only plain layout values are retained under the current world/state identity. Supplemental activity/XP reads and host commands do not repeat layout enumeration. Frontend lobbies use their selected mode's native FFA flag and distinct player containers, including when Game and Spectators share a placeholder numeric team ID.

**Move to Spectators** uses the exact selected lobby-player object in a frontend lobby. In a supported active match, it revalidates the selected PlayerState/controller connection, native spectator-team identity, pawn ownership and owned respawn component before changing anything. It records the original respawn flags as plain local values, blocks auto-respawn, marks the native spectator flags/team, releases/removes the owned pawn without a death/damage action, and sends the native spectator-state update. `StartSpectatingOnly` and native hooks are not used. Bots and postgame are excluded. Missing dependencies withhold the capability rather than guessing a spectator team ID.

Players moved to Spectators by this bridge can return to a selected native playing team when their original respawn settings and native pawn data remain available; original bot/auto-respawn/tick settings are restored before requesting a respawn. Other spectators can return through the custom lobby. Unsupported native transitions stay unavailable. Explicit native rejection/uncertain results are not automatically retried; a partially applied transition is reported as a failure. Active team changes do not guess at name-based lobby membership or rewrite saved modes. Synthetic tests cover table layouts, exact selection, FFA/container overlap, native flags/ownership, connection changes, disabled capabilities, replay handling and respawn restoration. Live spectator/camera/round-transition validation is still required.

### Automatic announcement closure (preview)

Collector `1.6.0-host-ownership` reads the current local player's native game-lobby view model, leader pointer and leader flag. While an announcement is open, two independent fresh observations at least six seconds apart must confirm that the host became a member, left the lobby, joined a different lobby, or that a previously observed game process exited. Missing objects, zero-player models, contradictory ownership fields and map travel remain unknown. A lobby exit requires both native lobby references to be absent in the current frontend world.

During unchanged active gameplay, SGL requests only membership every ten seconds while an announcement is open. This does not enumerate the roster, scoreboard, statistics or map metadata. Full match snapshots retain their existing event-triggered schedule. Confirmation stops rotation and local collection and edits the original Discord announcement to closed; it never posts a new message or automatically reopens one. Both the first close and retries carry the exact announcement ID, protecting a newer announcement that reuses the code. Network/rate-limit/server failures retry with backoff; uncertain or permission failures require review through Close Lobby. SGL must remain running and signed in. Closing SGL itself does not provide a cloud heartbeat or guaranteed closure.

Native, core, desktop and fake-Discord tests cover positive ownership/departure evidence, stale/missing/contradictory observations, narrow reads, announcement replacement, serialization and idempotent retries. Live leave/leadership-transfer validation is pending a restarted collector.

### Zero-kill automatic kicks (preview)

Collector `1.7.0-hosting` replaces the AFK and XP policies with one checkbox, enabled by default. After a completed hosted match, SGL removes remote human players with **exactly zero verified kills** who were observed playing at least two minutes before match end. The host, bots and spectators are exempt. Explicit opt-outs persist; legacy AFK/XP preferences migrate to the new default. No movement/aim/fire polling is required.

Participation is tied to the native PlayerState and its exact connection. A reconnect or observed spectator transition starts a new observation window. Fresh narrow ownership/phase observations advance a conservative lower bound on the end time; delayed postgame reads cannot make a short match or a late joiner eligible. Because the bound precedes the final frame, borderline players may be spared. A missing or ambiguous labeled Kills result never means zero. Final results must agree across two observations, and the bridge rechecks the player's exact connection, postgame phase and zero kills immediately before dispatch. Gun Game's known final-UI zero/reset issue is excluded from this moderation source. Unsupported kill boards are skipped. Interrupted matches and lost notification continuity suppress automatic removal. Rejected or uncertain removals are not retried.

Rotation waits up to fifteen seconds for moderation results and for requested removals to be verified. The local event list records attempts and reasons. Native/core/desktop fixtures cover timing boundaries, late joins, reconnects, missing/positive kills, role exemptions, phase changes, opt-out persistence and native pre-dispatch revalidation. Real remote-player removal with the new rule remains unverified.

### Lobby creation and lighter match reads (preview)

**Create lobby**, at the top of Hosting, creates a game lobby from **Play → Custom Games** using a fresh matchup from the selected SpinGate rotation. The default name is **SplitgateLifers**. Sign in to Discord first. SGL opens and fills the native form, resolves exact built-in variants or saved modes and map file identities, sets the native name field, and submits the game's normal creation event. The resulting native host lobby must confirm the name, map and mode before SGL announces it in Discord and enables stats. The creation controls disappear while a game or Discord lobby is open. **Start match automatically** is optional, saved locally and initially off. It starts only after the announcement is confirmed and stats are ready. Failure leaves the game unstarted with an error; an announcement failure can be retried through **Open Lobby**. Repeated native observations cannot duplicate announcement or start requests, and a changed lobby/account prevents the automatic start.

Collector `1.8.0-lobby-create` advertises the full creation capability. Existing lobbies are never left automatically. Missing or ambiguous selections stop before submission; changed drafts are checked again immediately before creating. Native submission is issued at most once, with a bounded confirmation wait. After an uncertain result, check the game before retrying. Inputs that could change the selected matchup are locked while creation runs. Creating from unrelated menu screens is not yet supported; open **Play → Custom Games** first. Live-validated on December 13, 2026: SGL created SplitgateLifers with Gun Game on Karman Station, confirmed the native name/code/map/mode and remained in pregame without a Discord post. Built-in creation uses the owned world's FrontEndDataSubsystem selection setters to initialize the native game options before submission; assigning only GameModeInfo leaves a new form incomplete and can trigger a game assertion. Saved-mode/custom-map branches have fixture coverage; their full creation flow still needs live validation.

Join/leave notifications request one coalesced roster-only read instead of repeated full discovery. Layout refreshes resolve cached object **paths and addresses**, validate their current world and reread the native labels; UObject wrappers are not retained. Custom-map/mode labels and the active Arena Royale zone are reused within their verified world/gameplay phase. This avoids global UObject enumeration on normal active-match roster changes. Pregame/postgame/real match transitions still permit bounded discovery. These changes target the identified scan paths; improvement in frame times still needs live measurement.

Saved bot filling is reapplied when each new gameplay phase begins, including multi-round modes that reuse the GameState. Inactive old bot components are not reused when a uniquely active, owned replacement is available. Matching human populations that already meet the saved count/balance do not trigger redundant native rebalance commands. Bounded correction and uncertain-result protections remain in place.
