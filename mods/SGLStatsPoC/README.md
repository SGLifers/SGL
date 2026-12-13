# Local scoreboard proof of concept

The Arena Royale extension reads the selected/current zone in the same postgame request as the scoreboard. It distinguishes the arena from the parent Split Worlds map, rejects ambiguous selections and stale world objects, and adds no gameplay polling. Run `python -m pip install lupa==2.8` then `python tests/arena_lua_checks.py` from the repository root for the isolated resolver and Lua syntax checks. Parser/attachment tests run in `tests/SGL.Statistics.Tests`.

Reads the host's existing Unreal scoreboard view model and saves a local JSON snapshot after a match. SGL integrates it with Collect stats and local combined match records. The stats reader has no network code and does not modify game objects. The bundled host-control module performs only explicit validated host actions; automatic local ban enforcement removes recognized banned accounts while SGL runs. Cloud-enabled SGL builds can submit a separate bounded display projection for supported modes; native object paths, raw game IDs and process diagnostics remain local. Existing game-log observations stay unchanged.

For the app workflow, SGL automatically prepares the collector and pinned runtime while Splitgate is closed. Launch the game afterward, then open a checked Collect stats lobby. **Settings → Repair stats setup** is a fallback. **Open local match records** opens the account's combined JSON folder. Collection continues across matches and stops when hosting collection closes or the account changes. See the [preview guide](../../docs/scoreboard-local-preview.md). The standalone tools below remain available for diagnostics.

The separate hosting channel periodically reads current-world mode/map labels without reading scoreboards or combat counters. It is read-only and uses the same runtime/nonce checks; it does not create Discord announcements. Lobby name/code extraction and automatic announcement details have been verified in hosted games.

## Standalone diagnostic install and use

Requires Windows, an existing working UE4SS installation, and this repository (or the POC ZIP with its folder structure intact). The installer does not install UE4SS or change its DLL/settings. Close Splitgate, then run from the repository/package root:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\install-scoreboard-poc.ps1
```

For a different Steam location, append `-GameFolder "D:\SteamLibrary\steamapps\common\Splitgate 2\PortalWars2\Binaries\Win64"`. The installer backs up `mods.txt` and any previous POC before enabling `SGLStatsPoC`; it preserves other mod registrations. Launch Splitgate normally afterward.

Before starting a hosted match, run:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\capture-scoreboard-poc.ps1 -Mode WatchEnd -TimeoutSeconds 3600
```

This watches for the **next** SERVER postgame event in the local game log, requests a snapshot after two seconds, and exits after that match. Run it again for another match. It makes at most three readiness attempts during postgame. It does not repeatedly read the scoreboard during play. Run one watcher/request at a time; avoid F6/F8 or another capture command while it is requesting its result. Start a new watcher after restarting the game; a rotated/replaced log is outside this POC's scope. The default log is `%LOCALAPPDATA%\PortalWars2\Saved\Logs\PortalWars2.log`; override it with `-LogPath` if needed.

Manual capture is also available: press **F8 while Splitgate is focused during postgame**, or run:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\capture-scoreboard-poc.ps1 -Mode Capture
```

Results are saved to **`%LOCALAPPDATA%\SGL\ScoreboardPoC\capture-*.json`**. A `not_ready` result is expected in the menu, during play, as a non-host, or when the postgame object cannot be selected unambiguously. F6 / `-Mode Discover` produces a separate, larger reflection diagnostic for development; it is not required for normal capture.

## Data and limitations

Protocol 2 tags each request with a fresh nonce and the current mod runtime session. Requested output is named `capture-<nonce>.json`; replies carry both identities. Stale startup commands, other runtimes and manual captures cannot satisfy the app's request. Manual F6/F8 snapshots remain diagnostic files without a request identity. The app additionally checks the live process/log generation, executable hash, postgame boundary, map and row structure before accepting a snapshot. It stores one immutable final attachment per log observation, separately from the cloud outbox.

The JSON envelope records schema/mod versions, UTC capture time, command and success. `data.status` must also equal `captured` before using a result. Data includes world/map asset, friendly map name, experience phase, installation-time game executable SHA-256/file version, scoreboard column labels, the game's FFA flag, team groups and player rows. Each row retains its observed name, bot/local flags, ordered display strings, and separately named raw game counters. FFA can still contain multiple underlying team groups; use `isFreeForAll`, not group count, to interpret it.

- Names remain as exposed by the game, including truncation. `playerId` is a raw game value, **not a Steam/Discord identity**; all test bots had ID zero. `rowId` is unique only within one snapshot. Duplicate names are retained.
- Display values are strings, including separators. A missing column label is omitted and `unlabeled` is true; no stat meaning is guessed. Raw `GameScore`, `RoundScore`, `Score`, and `KillPlusAssistCount` are retained under their source names, not assigned new meanings.
- Only the scoreboard owned by `BPC_GS_VMC_PostGame_C_*` is selected. The common/in-match view model can reference the same players with fewer labels; including both would duplicate rows.
- Capture runs on the game thread and requires host authority plus the postgame experience. A bounded reflection enumeration selects the exact scoreboard class; `FindAllOf` missed live controller-owned instances in this runtime. Arrays/output are bounded; errors produce a failed diagnostic rather than a partial successful result. Nothing is hooked into gameplay. Cloud-enabled SGL builds queue a separate bounded display projection for supported modes; the original game-log observation and private native diagnostics are unchanged.
- The raw snapshot has no durable match ID or verified Discord identity. The app's local envelope associates it with a durable game-log observation and retains that log's outcome evidence and raw, unverified timestamps. Unique observed names can supply provisional row-to-log links, but never verify Discord ownership. Disconnects, spectators and every mode remain unvalidated. Source object names are diagnostic, not stable identifiers. Retained scoreboard rows may omit players who left earlier; capture fails if required player references are no longer valid.
- Captures and reflection reports contain player names and local diagnostics. They stay outside the repository and are not bundled into the POC ZIP.
- The mod checks a small local command file every 500 ms. Scoreboard reads happen only for a capture request; discovery runs only when explicitly requested. Worker/reader files are loaded per request for development; restart after changing `main.lua` or disabling the mod.

## Validation recorded 2026-11-28

Tested on the local P2P executable with file version `PortalWars2-CL-643074`, using the already installed UE4SS runtime. After relaunching the finalized mod, live tests exposed and fixed Windows PowerShell 5.1's null backup-path binding and incomplete `FindAllOf` enumeration. The corrected capture transport was exercised through **Windows PowerShell 5.1**.

| Mode | Trigger | Result | Columns |
| --- | --- | --- | --- |
| Classic Team Deathmatch | Earlier manual postgame capture | One board, two teams, eight rows | XP, Kills, Damage, Deaths |
| King of the Hill | Automatic `WatchEnd` | One board, two teams, eight rows (seven bots) | XP, Kills, Damage, Deaths, Hill Time |
| FFA Deathmatch | Automatic `WatchEnd` | One board, eight rows (six bots), `isFreeForAll=true` | XP, Kills, Damage, Deaths |
| Takedown (OG) | Automatic `WatchEnd` | One board, two teams, eight rows (six bots), final round 3 | XP, Kills, Damage, Deaths |

All tests used Core with bots enabled. KOTH and FFA used 60-second rounds; Takedown used 30-second rounds with overtime disabled, retaining its best-of-five/first-to-three match structure. Live players joined the public FFA/Takedown tests. FFA retained seven native team groups for eight distinct player rows; it is not flattened or interpreted as a team mode.

Each of the three corrected automatic runs captured on its first readiness attempt, roughly three seconds after the SERVER postgame event, **without opening the scoreboard or pressing F8**. Takedown passed through two intermissions and three gameplay rounds without a capture; one final snapshot was created only at match end. Each successful JSON had eight distinct stat-source references, matching cell/label counts, no unlabeled cells, and valid map/build metadata. Values were checked in the reflected JSON, including zero values, number separators and nonzero hill time. A visual comparison against the on-screen scoreboard and testing of other modes, disconnects and spectators remain pending.

Local evidence under `%LOCALAPPDATA%\SGL\ScoreboardPoC`:

- KOTH: `capture-20261128-225620-10.json`
- FFA: `capture-20261128-230005-11.json`
- Takedown: `capture-20261128-230451-12.json`

These files contain real player names and are not committed or packaged.

The protocol-2 app integration was also exercised through the production `StatisticsCollection` class with an empty upload endpoint: a 60-second KOTH game on Core produced exactly one attached local match, eight distinct rows (seven bots), and XP/Kills/Damage/Deaths/Hill Time labels. Request identity, process/log generation, executable hash and map checks passed. The sealed outbox observation remained equal to the envelope's `gameLog` and contained no scoreboard. Its raw log boundary interval was 78.271 seconds, including post-round transition time; that interval must not be treated as active gameplay duration. The pilot's player data is retained only in ignored local artifacts.

The 12 Python/Lua and Windows transport tests cover postgame selection, no in-play stat reads, ambiguous roots, host/world isolation, duplicate names, incomplete player data, unlabeled cells, array bounds, reflection enumeration, JSON encoding, atomic command replacement, nonce/runtime correlation and complete SERVER event matching (including rejection of chat decoys). The .NET statistics suite also covers combined record persistence, unchanged cloud payloads, successive matches, intermissions, late cancellation and invalid attachment rejection:

```powershell
python -m pip install -r .\tests\scoreboard-poc-requirements.txt
python -m unittest discover -s tests -p "test_scoreboard_poc*.py" -v
dotnet run --project tests/SGL.Statistics.Tests -c Release
```

Tests use synthetic player names. Lua is executed through the development-only `lupa` package; players do not need Python.

## Disable / backups

Close Splitgate, then run (append the same custom `-GameFolder` if used during installation):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\disable-scoreboard-poc.ps1
```

This changes only the POC registration to zero. Source files, other mods and captures remain. Standalone-script backups are in `%LOCALAPPDATA%\SGL\ScoreboardPoC\Backups\<timestamp>`. App-installer backups are under `%LOCALAPPDATA%\SGL\Mods\<installation key>\Backups`. If restoring the complete old `mods.txt`, close the game first and check for other mod changes made since the backup; replacing the whole list would also restore those older registrations.
