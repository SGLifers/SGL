# SGL — SplitGate Lifers

A Windows community app for lobby hosts. Configure gamemodes, install community maps, associate maps with modes, share versioned packages, compare local Git revisions, and restore earlier configurations.

[Download SGL](https://github.com/SGLifers/SGL/releases/latest) · [Illustrated setup guide](https://sglifers.github.io/SGL/)

## Diagnostics

SGL records your Discord account, UTC time and app version when you sign in or launch with a saved session. While signed in, SGL automatically sends short diagnostic reports for SGL errors and detected Splitgate crashes. Turn this off in **Settings → Automatically send SGL and Splitgate crash reports**. [What is sent and how long it is kept](docs/diagnostics.md).

## Install

1. Download **SGL.zip** from this repository's release page and extract it to a writable folder.
2. Open **SGL.exe**. No separate .NET, Git, PowerShell, or browser runtime installation is needed.
3. If Windows blocks or removes the unsigned app, follow the [Windows Security guide](docs/index.html#windows-security). Verify the source and affected file before deciding whether to allow it.
4. Let SGL locate `%LOCALAPPDATA%\PortalWars2\Saved\Cloud\CloudSave`, or browse to another folder.
5. Save a custom mode in-game once if this PC has no custom saves. Close Splitgate before using **Save to game**.

The release targets Windows x64. Windows 10/11 compatibility needs testing on each host's supported OS configuration; the initial automated and desktop checks were performed on the development machine, not a clean Windows VM.

## Features

- Native WPF editor with 180 settings, including 60 objective-specific controls captured in-game. Includes separate Standard Rules/Tiebreaker editing, per-base SGL-extra markers, Bots, Spawning, hover descriptions, in-game slider limits and expanded numeric inputs. See the [settings audit](docs/settings-audit.md).
- Create modes from all 88 View All bases, including KOTH, TDM, SWAT, Arena Royale, Race, Gun Game, FFA, multi-team and event variants. Each retains its saved objective rules, team sizes and starting loadouts. See the [base template list](docs/base-modes.md). Six community presets include Sticky Fists and kill-refill 1v1 modes.
- Open existing modes, preserve unexposed options, edit starting loadouts, duplicate and rename.
- Randomize loadouts from the Loadouts page, with per-slot locks. Editor markers distinguish opened values from documented in-game ranges.
- Export individual modes as JSON.
- Local Git snapshots at startup/refresh and after saves. No account, external Git executable, or remote upload.
- Compare arbitrary retained revisions. Load an older version of an installed mode into the editor and save it as a new revision.
- Community map browsing with name/author search, category filters, previews, one-click download and installation, and local map .bin imports.
- Per-profile map-to-mode associations: keep maps independent, link several modes to a map, and open linked modes from the Maps tab. Select the map and mode separately in the game lobby.
- Delete installed maps and gamemodes with confirmation and automatic backups. Older saves and Map Lab edits move to the backup; associated content stays installed. Deleted modes remain available in Git history.
- Drag dividers to resize the installed-mode sidebar, settings categories and map details. Widths persist across restarts; Settings includes Reset pane widths.
- Automatic backups, complete-manifest restoration, stale-write checks and game-running guards.
- Automatic updates enabled by default: startup/background checks, signed metadata and verified downloads. Restarts wait for closed game/lobby and saved edits. The Windows executable itself is unsigned.
- Hosting workspace with live match controls, Original and Quick Play [playlists](docs/hosting.md#playlists), and a searchable playlist editor for official and installed content. Open Lobby and Close Lobby buttons manage verified Discord announcements. Lobby name/code, gamemode and map are detected from the game; match details update the existing announcement automatically. Game controls manage matches, bots, visibility, teams, kicks and [global bans](docs/host-controls.md#global-bans) through SGL's bundled bridge. Announcements use the configured [bot service](https://github.com/SGLifers/SGL-Discord-Bot). See [Hosting](docs/hosting.md) and [host controls](docs/host-controls.md).
- Mods workspace with automatic discovery of published Splitgate Reborn releases, Lua and native plugins, install/enable/disable/update actions, JSON configuration editing and reversible file backups. The first enable installs a pinned, verified UE4SS runtime and shared dependencies. See [Mods](docs/mods.md).
- Portable `.sglpack` files for maps, gamemodes and paired bundles. Recipients install through SGL with a complete backup.
- Maps and Gamemodes each have Installed, Community and My uploads views. Community combines the Architects map catalog and public SGL uploads; My uploads shows your publications, including legacy unlisted items. Discord sign-in, attributed immutable revisions, forks and pinned map-to-mode bundles are supported. The sharing endpoint is included in the app; publishing requires Discord sign-in. Offline packages work without an account. See [sharing](docs/sharing.md) and [deployment](sharing/README.md).

Unknown base variants are captured in history and exportable, but read-only. KOTH has no kill-scoring component in its saved template: its five kill/death/assist scoring controls are shown as unavailable. Existing custom rules may be ignored or clamped by the game. The installed-mode history uses stable FileIds: deleting/recreating a mode outside SGL produces a distinct identity. Startup scans cannot recover edits the game never saved or intermediate changes between scans. The history selector currently displays the latest 1,000 commits; older commits remain in the local repository.

Choose **New mode**, search for a base, select it and confirm with **Create mode**. To switch an existing mode, choose **Change…** beside **Base mode**. Review which edits transfer, which reset and how the defaults differ. SGL uses the new preset for any options outside the editor. **Change base** updates the editor. **Reset opened values** restores the original mode before saving. **Save to game** updates the same installed mode with a backup.

For Gun Game, open an installed Gun Game mode or choose **New mode → Gun Game → Create mode**. In the **Gun Game** category, choose each stage’s weapon and equipment. Use the arrows to reorder, **+** to duplicate or **×** to remove a stage. **+ Stage** appends a new stage. **Shuffle** randomizes all stages, including the final one. **Default** restores the original 25 stages and **All guns** builds 33 guns followed by Fubar, BFB and Fists.

The sequence applies to the selected rule phase. Use **Copy to Tiebreaker** or **Copy to Standard** to use it in both. An enabled score limit that equals the previous stage count follows the new count. **Match stage count** enables and synchronizes a disabled or different limit. Set other scoring and promotion rules under **Mode**. Close Splitgate before choosing **Save to game**.

Use the left sidebar for **Hosting**, **Gamemodes**, **Maps**, **Mods** and **Settings**. Maps and Gamemodes use an underlined **Installed / Community / My uploads** selector. **CloudSave folder**, refresh and complete-save backups are under **Settings**. **History** opens inside **Gamemodes → Installed**; **Back to editor** retains your unsaved changes. **Clear selection** is enabled only when more than one item is selected.

**Mods** has its own sidebar workspace. SGL discovers the latest published Splitgate-Architects/Splitgate-Mods release at startup and caches it for offline use. Choose the game installation under **Settings → Splitgate game folder** (automatically detected when a single Steam copy is found), close Splitgate, select a mod and click **Install & enable**. New mods are listed without enabling them. Reborn uses `ue4ss/SplitgateMods`, its shared core and native DLL sidecars. Updates keep the shared core and installed Reborn modules on the same release while preserving configuration files and disabled state. SGL migrates its managed legacy mod paths and keeps the statistics collector enabled. Stats setup automatically backs up and repairs recognized legacy runtimes. Unrecognized installations need review. The original budget configuration is translated when moving to Lab Budget. Unrelated `version.dll` files are retained. SGL itself stays in its own folder. The catalog follows published releases only; features described in newer upstream documentation appear after their release is published.

## Maps

Select an installed map to see its screenshot, read directly from the local archive. Previews work offline and refresh with the saved map; maps without screenshots show a placeholder.

Open **Maps → Community** to browse the Splitgate-Architects catalog alongside public SGL uploads. Use the source filter to show both sources or just one. **Maps → Installed** lists maps on this PC, with local deletion, tags, sharing and paired gamemodes. **Gamemodes** uses the same Installed, Community and My uploads views. Use Ctrl+click, Shift+click or **Select all** to choose maps, then **Install selected** with Splitgate closed. The button shows how many need installation and how many are already installed. Maps download and install one at a time, with a backup before each install. Cancel stops the queue and keeps completed installations; retry skips those already installed. Search and filters apply to the visible selection. The catalog is cached for offline browsing; downloads need a connection. Installation accepts map archives containing `World.cf1047`; prefab and gamemode archives are rejected. Existing map identities and unregistered files are never overwritten, protecting Map Lab edits. Maps are not executable code and no MapLoader script is run.

Catalog and map data come from the community repository over HTTPS. This catalog does not publish independent checksums or signatures: archive validation and recorded SHA-256 hashes detect local changes, but do not authenticate authorship. Current limits are 8 MB for the catalog, 128 MB compressed and 1 GB expanded for each map. Prefabs, automatic catalog-map updates and map binary Git history are outside this version. Shared publications have separate immutable revisions. Mode Git history remains independent; full backups include all registered map and mode archives.

Map associations are stored per CloudSave profile in `map-mode-links.json`; stable FileIds preserve links across SGL renames. They do not alter map data or gamemode payloads.

References: [MapLoader](https://github.com/Splitgate-Architects/Splitgate-MapLoader), [community map catalog](https://github.com/Splitgate-Architects/Splitgate-CommunityMaps), [community map website](https://splitgate-architects.github.io/Splitgate-CommunityMaps/).

## Delete and restore

Use Ctrl+click, Shift+click or **Select all** in the installed gamemodes or installed maps list, then **Delete selected** or **Delete local maps**. **Clear selection** deselects the list. Close Splitgate first. SGL confirms the selected names, validates the whole set, and creates one complete backup for the deletion. It removes the selected registrations in one index update and moves their archives into `Backup/SGL-*/RemovedFiles`. Native `.bin` saves in each identity folder, including unregistered older saves, are included. Unrelated files are retained. This prevents normal MapLoader folder scans from re-registering deleted saves. Deleting maps here affects local installations; community catalog entries remain available.

Use **Settings → Backups → Restore selected backup** for full restoration, or recover a deleted gamemode through the **History** button in Gamemodes. A full backup restore also restores other registrations to that earlier point. Associations are retained as local references and hidden while their map or mode is absent. If an archive is locked or changes during cleanup, SGL reports the retained path and writes a `cleanup-pending` receipt; do not run MapLoader until that file is handled. The committed index remains readable, and a full backup is available.

## Your data

SGL preferences, logs and per-CloudSave-profile Git repositories live under `%LOCALAPPDATA%\SGL`. Application updates leave this directory and game saves intact. History contains full configuration payloads but excludes installation ownership and archive timestamp noise. It is local and has no remote configured. Back up this directory separately for protection against disk loss.

Game-save backups live beneath `<CloudSave>\Backup\SGL-*`. Revision restoration changes one selected mode. Manifest restoration changes the full registration list and can hide later registrations; SGL explains this before writing and creates a safety backup. Historical archives are copied to fresh save paths, preserving current archives and recovering files the game changed in place. Registration FileIds stay stable; generated save IDs and paths change. Legacy `SG-*` / `SpinGate-*` backups remain untouched; index-only backups cannot be automatically restored without complete archive snapshots.

## Build and test

Install the .NET 10 SDK on Windows, then run:

```powershell
dotnet build src/SGL.Desktop/SGL.Desktop.csproj
dotnet run --project tests/SGL.Tests
./scripts/package.ps1 -Version 0.6.0
```

The test executable uses temporary game-save folders and a mock game-running probe. Never point a test host at real player saves. Development UI arguments `--cloud-save <folder> --data <folder> --no-update` isolate desktop checks. Production builds retain the real process guard.

## Releases and updates

See [RELEASING.md](RELEASING.md). The updater checks the latest public stable release at launch. It verifies an ECDSA-signed manifest and SHA-256, stages the new EXE, waits for application exit, retains the previous EXE, and requests healthy-startup confirmation. A failed startup attempts rollback. Network failure keeps the current app available. Unsaved or invalid edits defer updates. An automatic-update preference and manual check are available in Settings.

Windows may quarantine a new EXE or update helper. SGL does not change Windows Security settings; manual recovery may be needed. Normal use does not require administrator rights, but reviewing detections in Windows Security can require them.

## Architecture

`SGL.Desktop` owns the WPF interface and restart coordinator. `SGL.Core` owns payload mappings, consistent game-save reads, write transactions, history and update verification. `tools/SGL.Release` signs release metadata. Existing SpinGate schemas, templates and compiler were migrated with preservation tests. Map catalog/download handling is independent from mode configuration. Map installation follows MapLoader’s flat `MapCreator/<id>.bin` registration with a `custom-map` SaveId and recipient ownership; it preserves all unrelated manifest content.

Statistics collection is implemented with an incremental game-log parser, SQLite checkpoint/outbox and authenticated upload client. **Collect stats** is checked by default when opening a new lobby on Hosting; a successful checked announcement arms collection, which waits for verified game/log hosting evidence. Close Lobby, sign-out and account changes stop capture. Settings can change the log path for the next lobby.

The production statistics endpoint is embedded in SGL. Hosting arms account-bound collection when a checked Collect stats lobby opens; queued observations use durable retries. Operators can configure a different verified endpoint with `scripts/configure-statistics.ps1 -ApiUrl https://YOUR_API_ROOT` and rebuild. Game logs provide outcomes, raw scores and medals. Supported native postgame scoreboards add kills, deaths, damage and XP, with KOTH Hill Time verified in seconds. The statistics service is deployed in us-west-2. [SplitStatsInfra](https://github.com/SGLifers/SplitStatsInfra) owns the API, DynamoDB/S3, Discord aliases, seasons and deployment handoff; [SplitStatsWeb](https://github.com/SGLifers/SplitStatsWeb) owns the public dashboard and tournament archive. Public histories contain the latest ten matches; retained private contributions support season totals and alias backfills.

Run `dotnet run --project tests/SGL.Statistics.Tests -c Release` for portable parser, journal, local scoreboard association and mocked upload checks. Windows Hosting checks cover the checkbox/session workflow. The local scoreboard pilot and its game-build limits are documented below; live cloud authorization and representative host environments need separate deployment validation. See the initial [design](docs/stats-design.md), [source review](docs/stats-source-review.md) and [cost comparison](docs/stats-costs.md); the backend repository is authoritative for current service operations.

SGL automatically prepares the [postgame scoreboard collector](docs/scoreboard-local-preview.md) and its compatible runtime while Splitgate is closed. Launch the game afterward, then use Hosting's Collect stats workflow. Complete authoritative matches receive one validated local postgame snapshot. Cloud-enabled builds submit a bounded display projection for TDM, FFA, KOTH and Takedown; the backend resolves reviewed Discord aliases, excludes bots, preserves unknown values and replaces each match's contribution without double counting. For completed hosted matches, [participation](docs/hosting.md#match-participation) includes relative join and leave times and whether each player stayed connected. Raw native diagnostics and connection identifiers stay on this PC. Previously captured local records are not automatically uploaded. The [collector README](mods/SGLStatsPoC/README.md) documents reflected data, standalone diagnostic tools and live validation.

This is an unofficial community project, not affiliated with 1047 Games. See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Gamemode draft saving/recovery and map/gamemode share links are no longer available. Work in the editor and save to the game, export a configuration, or publish an upload. Existing draft files are left on disk. Publishing offers Public or Private visibility; older unlisted uploads remain in My uploads.
