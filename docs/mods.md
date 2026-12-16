# Mods

SGL 0.6.8 supports the published Splitgate Reborn package layout and migration from the earlier mod packages.

## Install and configure

1. Open **Mods**. SGL checks the latest stable [Splitgate-Mods release](https://github.com/Splitgate-Architects/Splitgate-Mods/releases/latest) at startup. **Refresh mods** checks again; the last verified release is cached for offline browsing.
2. Select the game installation under **Settings → Splitgate game folder**. SGL detects a single Steam installation automatically. This is separate from the CloudSave folder.
3. Close Splitgate, select a mod, and click **Install & enable**. SGL installs only the selected mod and its runtime/shared dependencies. Other new mods remain disabled, even when the upstream ZIP enables them by default.
4. Select a JSON configuration in the mod details, edit it, then **Save configuration** with Splitgate closed. SGL backs up every save and rejects invalid JSON or an edit based on a stale file. Shared-core JSON settings, when supplied by the installed release, are listed with the mod's own configs.
5. Launch Splitgate to apply the changes. **Mod guide** and **Commands & hotkeys** open the upstream references. Commands and reload keys depend on the installed release; the newest documentation may describe unreleased behavior.

The catalog uses **published stable releases only**, never a moving repository snapshot. At the time of this integration the latest published archive is **Splitgate Reborn 2.0.0** with 16 modules. Upstream guides already describe a different 2.1.0 module set. SGL discovers that set when its release is published; it does not present unreleased mods as installable today.

Reborn modules live under `ue4ss/SplitgateMods/<id>`, use the shared `sg2_core.lua` and `json.lua`, and are controlled by `ue4ss/SplitgateMods/mods.txt`. New module folders with `Scripts/main.lua` appear automatically. Stock UE4SS modules are excluded from discovery, known unsafe stock modules remain disabled, and `Keybinds : 1` stays last. The original `ue4ss/Mods` search root remains available for SGL's collector and existing mods.

## Native plugins and runtime

Reborn native sidecar DLLs are supported, including the published Better Bots, Better Music and Wall Run plugins. SGL verifies the release ZIP against its GitHub SHA-256 digest, normalizes the `Splitgate Reborn` wrapper (including Windows-created ZIP separators), validates every path and checks native plugins are Windows x64 DLLs. Mod installers, executables and PowerShell/batch helpers are rejected. The release's bundled `install_patch.bat` is never installed or executed.

Runtime compatibility remains pinned separately from discovery. The existing pinned UE4SS 4.0.0 bootstrap is prepared in staging on first install; Reborn's runtime is accepted only with the verified compatible DLL and proxy hashes. SGL installs the required layout/signature files and configures the additional mod folder, controlling list, EngineTick dispatch and OpenGL console renderer. Other console/preferences settings are retained. A future release requiring a different runtime needs an SGL compatibility update.

The release digest verifies download integrity, not independent code review. Native mod code runs inside the game when enabled; SGL's package/fixture tests do not establish every mod's gameplay compatibility.

## Updates and migration

**Update** installs the selected module and updates the shared core and other installed Reborn modules together to avoid mixing core API versions. Existing enabled/disabled choices and JSON/config.lua files are retained; missing default keys are left to the mod's own config loader. Locally edited script/native code blocks an overwrite. New mods remain opt-in.

For SGL-managed older installations, matching legacy mod IDs move from `ue4ss/Mods` to `ue4ss/SplitgateMods` while preserving their JSON settings. Original configs are retained, and duplicate old entry points/enable markers are removed in the backed-up transaction. Installing **Lab Budget** translates the original **Map Editor Budget** `BudgetLimit` into `budget_limit`, then disables the old mod. In later releases, merged host modules and Bot Chatter are retired when their replacements are installed. Reborn modules absent from a newer catalog are disabled with an explanation; their files and personal data remain available. SGL does not enable replacement mods without a selection.

The combined activation list preserves the existing SGL statistics collector. Repairing/updating that collector subsequently uses the active controlling list, so it remains enabled after Reborn installation. Shared-core updates and mod changes do not modify CloudSave maps or gamemodes. Generated music packs, maps, camera bookmarks, histories and other user files not owned by a release are left alone.

Starting with SGL 0.6.9, stats setup checks the UE4SS DLL, proxy, both layout files, signature and shared helper at startup. Leave SGL open and close Splitgate. SGL automatically backs up and repairs recognized legacy installations, verifies the result and keeps existing mod selections and settings. Unknown runtimes or conflicting proxies require review. Settings → Repair stats setup is an optional retry. Unrelated files such as `version.dll` are retained. Keep SGL itself outside the game DLL folder.

## Backups and recovery

Receipts and operation backups live under `%LOCALAPPDATA%/SGL/Mods/<installation-key>/Backups`, separately from CloudSave backups. **Open mod backups** opens this location.

Select a completed operation under **Mod backups** and choose **Restore selected mod backup**. Restore newer operations first. SGL checks the files' after-hashes, creates a safety backup, and restores the original bytes and receipt. A Reborn migration restore also restores the prior loader settings, flags and legacy code. Later/external edits block replacement. Failed transactions roll back; a conflicting external change is recorded as `recovery-needed` with its backup location.

## Verification

Core and desktop checks cover release discovery, offline browsing, the two package layouts, native headers, path protection, configuration editing and action availability. The runtime smoke check uses the verified published 2.0.0 archive in non-executable fixture installations. It verifies fresh native-mod installation, opt-in activation, legacy JSON/budget migration, collector coexistence, shared-core updates, rollback, stale/local edits, incompatible runtimes and running-game/write-failure guards. No mod DLL is loaded by these checks. Live gameplay validation remains separate.

Sources: [Getting Started](https://github.com/Splitgate-Architects/Splitgate-Mods/blob/master/docs/Getting-Started.md), [Mods Guide](https://github.com/Splitgate-Architects/Splitgate-Mods/blob/master/docs/Mods-Guide.md), [Commands & Hotkeys](https://github.com/Splitgate-Architects/Splitgate-Mods/blob/master/docs/Commands.md), [Mod Development](https://github.com/Splitgate-Architects/Splitgate-Mods/blob/master/docs/Mod-Development.md), [AI Workflow](https://github.com/Splitgate-Architects/Splitgate-Mods/blob/master/docs/AI-Workflow.md).
