# Automatic Hosting setup

Included in **SGL 0.6.8**.

## Behavior

- Stats dependencies and the bundled collector install automatically after the game folder is found and Splitgate is closed. The pinned runtime and collector are committed in one backed-up transaction. Current installations are skipped; missing owned dependencies can be repaired. Unrecognized edits and unmanaged conflicts require review rather than being overwritten.
- Automatic updates default on. Checks run at startup and every 30 minutes. A verified update waits for a closed game/lobby, stopped collection, saved edits and idle mod/library operations. Explicit opt-outs and a declined manual restart are respected.
- Hosting collection status contains only Current match and Last match.
- Map/mode inputs are replaced by read-only detected labels. A separate nonce/runtime-bound collector channel reads current authoritative game metadata periodically. It does not sample combat counters or compete for the postgame transport lock. Memory is the only source for these labels; unavailable or unverifiable values stay unknown. Game logs continue to supply statistics, not Hosting metadata.
- Existing Discord cards update when detected details change. Spins remain suggestions, and missing custom/arena titles do not inherit the previous map or the parent world name.
- Lobby name/code are read from the native custom-lobby configuration after proving current-instance ownership and local leadership; no manual or log fallback is used.

## Validation

- Core checks passed, including fresh dependency installation, game-running deferral, idempotence, missing dependency repair, rollback and preserving local edits.
- Statistics parser/journal/scoreboard tests passed.
- Hosting and Mods desktop checks passed with isolated files and mocked HTTP. Hosting coverage includes detected-detail updates, same-card request identities, unknown transitions, source removal, recovery and safe update deferral.
- All 28 scoreboard Lua/transport tests passed, including read-only current-world authority checks and independent hosting/capture channels.
- Real pinned UE4SS packages were staged and installed in a non-executable fixture without enabling unrelated mods.
- The preview was launched locally with Splitgate closed. Automatic collector setup completed with a backup; the simplified UI and enabled update preference were inspected.

Fresh-match checks confirmed periodic live map/mode detection and updates to the existing Discord announcement. Lobby name/code were checked against the in-game lobby. Broader mode combinations still need testing. No production bot/service change is needed because the existing announcement API already accepts both fields.
