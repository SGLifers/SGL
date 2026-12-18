# Map and gamemode rotation (preview)

The Hosting page can apply a matchup directly to your custom lobby and start it. This uses SGL's bundled bridge; no separate SGA host mod or cloud service is needed. The new bridge requires Splitgate to be closed during installation, followed by a game restart.

## Next match

Choose a rotation preset and click **Spin** to preview the next map and gamemode, then **Next match** to apply them. If there is no displayed result, Next match spins first. From an active match, SGL asks before ending it; that interrupted match is excluded from completed-match statistics. From postgame it waits for the completed scoreboard when collection is running, then returns to the lobby. SGL waits for Splitgate to confirm both selections.

**Start next match automatically** is on by default. Turn it off to stay in the lobby after **Next match** or automatic rotation applies the map and gamemode. Choose **Start match** when everyone is ready. SGL remembers this choice separately from the automatic start option beside **Create lobby**.

Installed custom maps are selected by their file identity and the game's native UGC map view model, preserving P2P map streaming. Built-in modes use the exact variant identities in the base-mode catalog. Installed custom modes use their exact in-game names so their saved rules are retained. Duplicate or unavailable native selections stop rotation with a message. A missing map never results in starting the old map with a new mode. Keep the desired maps installed before playing.

## Rotation editor

1. Choose **Edit rotation** to change the active preset or **+ New** to start an empty one.
2. Pick a map list or create one. Check the modes that can use that list on the left and the maps they can draw on the right. For example, give Takedown a simulation list and link Team Deathmatch and Domination to a separate arena list. Modes linked to several lists draw from the union of their maps.
3. Search either column and filter by source. **Selected only** reviews the checked items for this list. **Select shown** and **Clear shown** only affect the current filtered results. You can switch lists without losing changes.
4. Choose **Save rotation** to commit all lists together. **Cancel** discards the editing session. Re-enable automatic rotation when ready.

The verified P2P menu exposes 35 selectable official maps and 89 selectable official gamemodes, including The Lab. SGL bundles this catalog for offline use. Community maps use the save index's `custom-map` marker. Me lists other registered map saves. Custom modes come from the installed game saves. No content is downloaded or installed by editing a rotation. Choose combinations that the game supports.

Official modes use their exact variant even when an installed mode has the same name. **Group** offers SWAT and Shotty Snipers Team as single entries with an equal draw between three factions. Choose an individual faction under Official to fix the loadout. Custom modes use the saved name, so rename duplicate custom modes in Gamemodes first.

Installed maps keep their file ID, including numeric download suffixes such as `(1)` with collector 1.9.4. Same-named maps receive distinct rotation labels. A missing pinned map stops the transition. Older text entries that cannot be matched remain under **Other** so you can review or replace them.

## Automatic rotation

**Automatically rotate after matches** is enabled by default and uses the queued preview or draws a new matchup after each completed match. Your explicit checkbox choice is saved; keep SGL open to rotate. SGL must observe the active match and its final postgame phase before automatically advancing. Opening SGL at an existing postgame screen does not trigger an unattended rotation.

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

### Returning from Select Map (collector 1.9.7 preview)

When creating a lobby or rotating to a custom map, SGL closes its map picker before submitting the lobby settings. It checks that the picker has closed and that the selected map still matches the requested file. If the picker stays open, SGL stops the selection without submitting the lobby settings. Press **Back** in Splitgate, check the lobby, then retry if needed.

After Splitgate confirms the map and mode, SGL waits for the lobby controls to be available before requesting a start. The automatic start settings still apply.

### Shuffle teams between matches (collector 1.9.3 preview)

**Shuffle teams between matches**, below Automatic rotation, is on by default. An explicit opt-out is saved locally. Before a start requested through SGL—including Next match and automatic rotation—SGL randomly distributes active human players across the selected mode's native teams, keeping human counts within one player. Spectators stay spectating. FFA and solo lobbies need no moves; bots retain the existing fill/balance policy.

SGL requests the game's parameterless `RandomizeTeamsAsync` once, then verifies balanced active teams and unchanged participant/spectator membership before starting. A player can remain on the same team. A changed roster, lost host ownership, rejected shuffle or timeout stops the start rather than retrying the operation. Cancellation stops the start; an accepted shuffle remains applied. The bounded reads run only in the custom lobby, with no additional active-match polling. Starts performed directly in Splitgate are outside this option. Collector `1.9.3-native-shuffle` is required. Close Splitgate for automatic collector installation, then relaunch it.

The previous 1.9.2 per-player implementation supplied a team view model to `AddOrMovePlayerToTeamAsync`, whose reflected parameter is a `GF1047TeamId` struct. This rejected lobby moves and blocked the following match start. Runtime reflection confirmed both signatures; the corrected manual lobby/spectator move supplies `{TeamID=...}`, while shuffling uses the native randomizer. Native tests enforce these parameter types and one-call replay behavior. Live shuffle/automatic-start validation remains pending the collector upgrade.

### Create a lobby from the rotation (collector 1.8.0 preview)

From Splitgate's **Play → Custom Games** menu, sign in to Discord and choose **Create lobby** at the top of SGL Hosting. This draws a fresh compatible map and mode from the current rotation, displays the choice in SpinGate, and creates **SplitgateLifers** without manual form entry. Both selections must resolve before submission; SGL confirms the resulting native lobby instead of assuming the create call succeeded. It then announces the lobby in Discord and enables stats. **Start match automatically** is a saved optional choice beside Create lobby; a start is sent only after the announcement succeeds and stats are ready. Otherwise the lobby remains in pregame. Create controls are hidden while a lobby is open. Existing **Next match** and bring-your-own lobby workflows remain available. No AWS change is required.
