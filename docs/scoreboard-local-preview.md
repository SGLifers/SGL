# Postgame scoreboard collection

SGL attaches the host's final scoreboard to the game-log match on this PC. With Collect stats enabled in a cloud-enabled build, a separate bounded observation submits supported display columns to the community statistics service. Original game-log observations stay immutable. Raw native diagnostics and combined JSON records remain local.

## Set up

1. Open SGL. It finds the game installation in Steam when there is one unambiguous installation; otherwise choose the correct game folder in Settings.
2. Keep Splitgate closed while SGL automatically prepares the pinned UE4SS runtime and collector. It creates a backup, preserves unrelated mods, and refuses unrecognized edits. No other community mod is required. If the game is already running, setup waits until it closes.
3. Launch Splitgate after setup finishes. Use Settings → Repair stats setup only if automatic setup reports an issue.
4. In Hosting, leave Collect stats checked and choose Open Lobby. Collection waits for subsequent authoritative matches.
5. Finish a match and remain in postgame briefly. Current/last-match status appears in Hosting; local records remain accessible from Settings.

## Files and association

The Hosting tab's **Collection status** panel contains only current-match and last-match status. A remembered checked collection preference resumes subsequent-match collection after reconnecting the same cloud announcement; opt-outs remain off. Matches already in progress are not imported. Local records and repair controls remain in Settings. See [Hosting](hosting.md#statistics-collection).

- Combined records: `%LOCALAPPDATA%\SGL\Statistics\<account hash>\Matches\<observation ID>.json`.
- The SQLite journal alongside Matches retains the local records and the separate original upload outbox.
- Raw snapshots and transport status: `%LOCALAPPDATA%\SGL\ScoreboardPoC`.
- App-installed collector backups: `%LOCALAPPDATA%\SGL\Mods\<installation key>\Backups`.

Each combined record retains the original game-log observation under `gameLog`, raw log timing under `timing`, and capture state under `scoreboard`. The capture must match a fresh request, mod runtime, game executable hash, current process/log generation, final authoritative postgame boundary and map when the log supplies one. Manual or older snapshots cannot satisfy a new request. A later match or stopped session cancels outstanding work. A finalized attachment is immutable and repeated postgame events do not add another attachment.

Only complete authoritative SERVER postgame matches qualify. Intermissions do not trigger captures. Missing or ambiguous scoreboard data leaves the game-log result intact, with a local unavailable/rejected/cancelled state. Check that the collector was installed and the game restarted, then test the next match. There are at most three readiness attempts for each match, rather than repeated scoreboard reads during gameplay.

Cloud interpretation supports the verified P2P build. XP, Kills, Damage and Deaths map by their labels; KOTH Hill Time is measured in seconds, confirmed against the displayed 17-second pilot value. Zero remains a real zero; unknown columns/formats are excluded from totals and retained privately. Bot flags exclude bots from player totals. The server resolves humans using reviewed Discord aliases. Legacy generic Deathmatch captures can become TDM or FFA; new captures also supply the displayed base gamemode name from memory. Extended variant names and rule overrides are outside this collection scope.

Previously captured local records are not automatically uploaded. Future checked hosting sessions submit the supported projection. Development builds without the cloud feature enabled continue saving scoreboards only on this PC. The dashboard supports season totals and the latest ten player/mode matches; Initial season includes all collected history until an admin starts another season.

## Interpretation and limits

Arena Royale is identified by the server's `Hangman` experience. Its scoreless winning-team outcome can complete a match only with explicit Arena mode evidence and a final server postgame boundary. The shared Takedown outcome/medal does not change its mode. The postgame Lua reader resolves a unique voted zone, or a unique current-player zone when no voted selection exists. It checks the world object's address, excluding stale objects with identical world names. Ties and missing metadata remain unknown. The parent world, such as Split Worlds, remains available for capture validation.

The Arena scoreboard may name humans missing from its scoreless log roster. These become observed participants with explicit bot flags; names do not verify a Discord identity. Missing log medals remain unknown. Only the arena name/source and displayed scoreboard values are uploaded. Exact placement, wins, assists and revives are not inferred from the four verified scoreboard columns or Top 3/Top 5 medals.

Keep the supplied column labels, display strings, bot flags and FFA flag. Unlabeled values remain unlabeled. Underlying team groups in FFA are retained rather than interpreted as competitive teams.

Name-based row links are provisional and require a unique match in both directions. Bots are excluded from those links. An observed name, truncated name or raw game player ID never proves a Discord identity. Cloud alias resolution is unchanged.

Log timestamps are retained as raw strings with `clockStatus=unverified_game_log`. A duration is calculated only when those timestamps parse consistently; it is the interval between experience boundaries, can include transition time, and is not active gameplay duration or a verified UTC match time. Disconnects, spectators and every gamemode have not been validated. A scoreboard can omit players who left earlier.

The read-only collector was tested with the local P2P game build `PortalWars2-CL-643074`. Rerun installation after a game update to refresh build metadata, and validate again before relying on new builds. See the [collector validation notes](../mods/SGLStatsPoC/README.md).

## Multi-team Hotzone validation

The 0.6.5 preview also recognizes the explicit `MultiteamHotzone` experience and permits its verified automatic native scoreboard uploads. `MultiTeam_Fracture` displays as Fracture. The observed postgame board has XP, Kills, Damage, Deaths and Captures across three teams; the service interprets Captures only for this mode. The 2026-11-28 live capture retained 23 rows (21 humans and two bots). Bots remain excluded from public totals.

The separate `artifacts/hotzone-preview/app/SGL.exe` build includes this support. Switch builds at a break; collection still starts with the next match boundary. No in-progress recovery or general historical upload feature was added.

## Team names and Domination

The team preview (`artifacts/teams-preview/app/SGL.exe`) adds Domination native uploads and carries the scoreboard's `TeamData.Name` into the cloud projection. Names are optional, bounded and read only at postgame; FFA uploads omit them. Native group indices remain separate from names. The service distinguishes Multi-team Domination from regular Domination when more than two nonempty groups are captured, and maps the displayed Captures column.

The automatic 2026-11-28 Erosion pilot captured Alpha, Bravo and Charlie, with 22 humans and one bot. Public rows retained every observed team name and metric; the bot was excluded. The local per-request reader was updated atomically with a backup, without controlling or restarting the game. The already-running older preview retained the capture locally; this single pilot was queued under its original identity after validation. Future automatic uploads require the team preview. In-progress recovery and general historical upload remain unavailable.

## Memory labels and named results

The 0.4.0-memory-labels collector reads `GameState.GameVariant.VariantName`, the base mode's displayed name. It does not collect extended variant names or rule overrides. The service uses this name for mode labels and distinct mode filters, including Multi-Team Big Head Snipers and FFA One in the Chamber. Multi-team Domination retains its complete mode name when Domination has more than two scoreboard groups.

Team identities use `TeamID.TeamID` and `TeamData.Name` from the same postgame team object. Group order, placement and color do not establish identity. The log's existing point totals and winning IDs remain the outcome evidence; the service joins those IDs to captured names. FFA omits team identities. A new world instance cannot borrow a scoreboard from an earlier instance with the same asset name.

For custom maps, the host lobby's selected `GameConfig.GameMapInfo.AuthoredAssetInfo` supplies title and author. Its `GetMapAsOnlineGameContent()` file/save IDs must both match the loaded world's `MapContentDefinition`; both must be nonzero UUIDs. Different content-type wrapper enums can describe the same ID pair. Stale selections, multiple matching candidates or missing metadata leave the title unavailable. Object references and ID-comparison diagnostics remain local; only the bounded name, author and map IDs enter the cloud observation.

Live local pilots on 2026-11-29 verified FFA One in the Chamber (Goliath) on Abyss, King of the Hill on PORTALTOWN by CXG PLAYS, and Multi-Team Big Head Snipers on Simulation Divide. The final pilot established IDs 0/1/2 as Alpha/Bravo/Charlie, with Alpha winning and Charlie placing second. These are captured per match, not a universal historical naming assumption. Manual diagnostic captures were not uploaded. Existing records without a captured ID-to-name mapping remain unresolved.
