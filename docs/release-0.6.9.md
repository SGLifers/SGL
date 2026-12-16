# SGL 0.6.9

## Automatic stats repair

Close Splitgate and leave SGL open after updating. SGL checks the runtime automatically, backs up changes and repairs recognized older installations. If Splitgate is running, repair waits until it closes. Start Splitgate again once setup finishes. No Settings button is required.

- Checks the patched UE4SS DLL, both layout files, proxy, signature and shared helper even when another installer supplied them.
- Preserves existing mod selections and settings. Unrecognized runtimes and conflicting proxies stay untouched.
- Verifies repaired files and rolls back failed installations. This repair applies to future matches. It does not resubmit old match records.

## Hosting and gamemodes

- Create lobbies from the menu, announce them on Discord and optionally start the first match. Use searchable rotation lists for official and custom content.
- Manage players by team, move spectators, shuffle teams and balance bots toward a combined player count.
- Review the rotation, team shuffle and automatic kick options before hosting. Automatic kicking targets zero kills after at least two minutes of participation.
- Edit Gun Game progression and equipment. Save custom slider values without a confirmation dialog. Share modes using the expanded base catalog.

## Stats

The collector adds match awards, headshot kills, teabags and additional per-weapon data where the game supplies usable evidence. Quick-swap and portal-death kills still need live verification.

For a manual install, download **SGL.zip**, extract it into its own folder and launch **SGL.exe**. Windows x64. The executable is unsigned. SGL verifies the signed update manifest before installing an update.
