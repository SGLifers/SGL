# Map and gamemode rotation (preview)

The Hosting page can apply a SpinGate matchup directly to your custom lobby and start it. This uses SGL's bundled bridge; no separate SGA host mod or cloud service is needed. The new bridge requires Splitgate to be closed during installation, followed by a game restart.

## Next match

Choose a rotation preset and click **Spin** to preview the next map and gamemode, then **Next match** to apply them. If there is no displayed result, Next match spins first. From an active match, SGL asks before ending it; that interrupted match is excluded from completed-match statistics. From postgame it waits for the completed scoreboard when collection is running, then returns to the lobby. The next map and mode must both be confirmed in the native lobby configuration before SGL starts the match.

Installed custom maps are selected by their file identity and the game's native UGC map view model, preserving P2P map streaming. Built-in modes use the exact variant identities in the base-mode catalog. Installed custom modes use their exact in-game names so their saved rules are retained. Duplicate or unavailable native selections stop rotation with a message. A missing map never results in starting the old map with a new mode. Use unambiguous names in Configure rotation; keep the desired maps installed before playing.

## Automatic rotation

**Automatically rotate after matches** is enabled by default and draws another matchup from the selected preset after each completed match. Your explicit checkbox choice is saved; keep SGL open to rotate. SGL must observe the active match and its final postgame phase before automatically advancing. Opening SGL at an existing postgame screen does not trigger an unattended rotation.

When stats collection is running, automatic rotation waits for the current match's locally attached scoreboard and an idle collector. Cloud publication does not need to finish. If capture fails or the lobby never becomes ready, the operation times out instead of discarding the scoreboard or repeatedly invoking native functions. With collection off, it still waits at least eight seconds in postgame before returning to the lobby. Round transitions and intermissions do not count as completed matches.

**Cancel rotation** prevents further requests. A native action already sent cannot be undone. Changing account, preset or rotation configuration stops the automation; a different lobby or collector runtime also stops it. Requests are nonce-correlated, expire quickly and are never automatically retried. A selection can finish applying after cancellation, but SGL sends no subsequent start request. Use one rotation controller at a time; disable SGA LobbyHost's automatic playlist rotation when using SGL's automation.

## Implementation and validation

Collector `1.1.2-host-rotation` adds bounded `select` and postgame-only `return` actions to the existing native host-control protocol. Selection opens the game's setup scene, resolves both native view models, commits through `ApplyLobbyConfig`, and independently checks the committed lobby model before reporting success. Saved modes are selected through the current native mode list, including their saved rules. The category callback receives its actual displayed tile widget. Custom maps use the native **Me** provider and current map-browser items; their file identities can be GUIDs or catalog slugs. Returning to the lobby uses `ReturnToMainMenuHost` only after final postgame. There are no console travel strings, arbitrary code execution, gameplay hooks or direct save-file edits.

Selection advances through the bridge's existing game-thread polling loop rather than nested delayed callbacks. Lobby widgets are resolved again after travel, and selection jobs release their native view-model references when finished. These changes address failures found during repeated live transitions; a successful first selection alone is insufficient validation.

The approach was reviewed against SGA's [map rotation implementation](https://github.com/Splitgate-Architects/Splitgate-Mods/blob/master/ue4ss/SplitgateMods/LobbyHost/Scripts/maps.lua) and [commands](https://github.com/Splitgate-Architects/Splitgate-Mods/blob/master/docs/Commands.md). SGL has its own bounded implementation and does not import that module.

Synthetic native checks and desktop/core fixtures cover selection, exact variants and custom map identity, missing/ambiguous targets, virtualized category tiles, native rejection, draft restoration, postgame-only return, duplicate requests, context changes, capture gating, cancellation and stale acknowledgements.

Live validation on December 12, 2026 used private lobbies and short saved TDM/KOTH fixtures, with the user's original SGA mod configuration restored. Three consecutive automatic returns/selections/starts succeeded: TDM/Academy, KOTH/Abyss, then TDM/Academy. Saved rules were retained. Declining active-match Next sent no end action; accepting it and then cancelling left the game in postgame without further return/selection/start requests. Missing saved-mode and map targets rejected, and the original lobby map/mode remained unchanged. A locally installed Portaltown Rainfall map with a slug identity was also selected and loaded with its actual custom geometry. Test modes and the temporary preset were removed afterward. Earlier preview iterations crashed during repeated transitions; the release remains a branch preview, not an official update.

Known limits: collection-gated rotation has automated coverage, but these unattended live cycles did not announce a Discord lobby or upload test matches. Round-based modes still need live validation. Collector 1.7.0 closes bridge-owned selection scenes on failure; already committed game changes cannot be undone. The existing memory-label pipeline only accepts GUID custom-map identifiers, so some slug-based maps can load correctly while Hosting displays the underlying template map. Rotation selection itself verifies the native custom-map file identity. Automated checks and this small live sample do not establish compatibility with every mode or mod combination.

### Hosting refinements (collector 1.7.0 preview)

Automatic rotation is enabled by default; explicit checkbox choices persist. Custom map selection checks both native **Me** and **Community** providers, matching exact file IDs when available. A missing or ambiguous target rejects the transition without starting a different map. Saved-mode resolution is retained while the map browser replaces its selector, so closing the saved-mode list does not invalidate a resolved choice. Delays use the same wall clock in the request loop and selection worker. Failure closes bridge-owned selection scenes; uncertain native writes are never retried.

### Shuffle teams between matches (collector 1.9.2 preview)

**Shuffle teams between matches**, below Automatic rotation, is on by default. An explicit opt-out is saved locally. Before a start requested through SGL—including Next match and automatic rotation—SGL randomly distributes active human players across the selected mode's native teams, keeping human counts within one player. Spectators stay spectating. FFA and solo lobbies need no moves; bots retain the existing fill/balance policy.

Each shuffle is a new random draw, so a player can remain on the same team. SGL verifies the assignments before starting. A changed roster, lost host ownership, rejected move or timeout stops the start rather than retrying uncertain moves. Cancellation stops further moves and the start; already accepted moves remain applied. The bounded reads run only in the custom lobby, with no additional active-match polling. Starts performed directly in Splitgate are outside this option. Collector `1.9.2-team-shuffle` adds a dispatch check so a player who moved to Spectators cannot be pulled back into play by a pending shuffle. Close Splitgate for automatic collector installation, then relaunch it.

### Create a lobby from the rotation (collector 1.8.0 preview)

From Splitgate's **Play → Custom Games** menu, sign in to Discord and choose **Create lobby** at the top of SGL Hosting. This draws a fresh compatible map and mode from the current rotation, displays the choice in SpinGate, and creates **SplitgateLifers** without manual form entry. Both selections must resolve before submission; SGL confirms the resulting native lobby instead of assuming the create call succeeded. It then announces the lobby in Discord and enables stats. **Start match automatically** is a saved optional choice beside Create lobby; a start is sent only after the announcement succeeds and stats are ready. Otherwise the lobby remains in pregame. Create controls are hidden while a lobby is open. Existing **Next match** and bring-your-own lobby workflows remain available. No AWS change is required.
