# Map and gamemode rotation (preview)

The Hosting page can apply a SpinGate matchup directly to your custom lobby and start it. This uses SGL's bundled bridge; no separate SGA host mod or cloud service is needed. The new bridge requires Splitgate to be closed during installation, followed by a game restart.

## Next match

Choose a rotation preset and click **Spin** to preview the next map and gamemode, then **Next match** to apply them. If there is no displayed result, Next match spins first. From an active match, SGL asks before ending it; that interrupted match is excluded from completed-match statistics. From postgame it waits for the completed scoreboard when collection is running, then returns to the lobby. The next map and mode must both be confirmed in the native lobby configuration before SGL starts the match.

Installed custom maps are selected by their file identity and the game's native UGC map view model, preserving P2P map streaming. Built-in modes use the exact variant identities in the base-mode catalog. Installed custom modes use their exact in-game names so their saved rules are retained. Duplicate or unavailable native selections stop rotation with a message. A missing map never results in starting the old map with a new mode. Use unambiguous names in Configure rotation; keep the desired maps installed before playing.

## Automatic rotation

Enable **Automatically rotate after matches** to draw another matchup from the selected preset after each completed match. This option is off whenever SGL starts; keep SGL open to rotate. SGL must observe the active match and its final postgame phase before automatically advancing. Opening SGL at an existing postgame screen does not trigger an unattended rotation.

When stats collection is running, automatic rotation waits for the current match's locally attached scoreboard and an idle collector. Cloud publication does not need to finish. If capture fails or the lobby never becomes ready, the operation times out instead of discarding the scoreboard or repeatedly invoking native functions. With collection off, it still waits at least eight seconds in postgame before returning to the lobby. Round transitions and intermissions do not count as completed matches.

**Cancel rotation** prevents further requests. A native action already sent cannot be undone. Changing account, preset or rotation configuration stops the automation; a different lobby or collector runtime also stops it. Requests are nonce-correlated, expire quickly and are never automatically retried. A selection can finish applying after cancellation, but SGL sends no subsequent start request. Use one rotation controller at a time; disable SGA LobbyHost's automatic playlist rotation when using SGL's automation.

## Implementation and validation

Collector `1.1.0-host-rotation` adds bounded `select` and postgame-only `return` actions to the existing native host-control protocol. Selection opens the game's setup scene, resolves both native view models, commits through `ApplyLobbyConfig`, and independently checks the committed lobby model before reporting success. Custom map browsing uses the native UGC provider. Returning to the lobby uses `ReturnToMainMenuHost` only after final postgame. There are no console travel strings, arbitrary code execution, gameplay hooks or direct save-file edits.

The approach was reviewed against SGA's [map rotation implementation](https://github.com/Splitgate-Architects/Splitgate-Mods/blob/master/ue4ss/SplitgateMods/LobbyHost/Scripts/maps.lua) and [commands](https://github.com/Splitgate-Architects/Splitgate-Mods/blob/master/docs/Commands.md). SGL has its own bounded implementation and does not import that module.

Synthetic native checks and desktop/core fixtures cover selection, exact variants and custom map identity, missing/ambiguous targets, native rejection, draft restoration, postgame-only return, duplicate requests, context changes, capture gating, cancellation and stale acknowledgements. A controlled in-game rotation with the updated collector is still required before publishing this feature. In particular, official/custom map streaming, saved custom modes, natural completion and round-based modes need live coverage. Automated checks do not establish mode-wide native compatibility.
