# SGL 0.6.11

## Hosting

- When creating a lobby, SGL closes the map picker and waits for Splitgate to confirm the selected map and gamemode. If **Start match automatically** is on, SGL waits for the Discord announcement and stats setup before requesting a start.
- Turn off **Start next match automatically** to apply a map and gamemode with **Next match** or automatic rotation, then start the match manually.
- SGL balances new arrivals across teams while keeping existing players in place. **Enable bots** fills open player slots up to the lobby size and balances bots automatically in supported modes.
- Original and Quick Play use Takedown OG. Quick Play now uses FFA One in the Chamber (Goliath) in place of the team Cadence variant.

## Diagnostics

SGL records the latest Discord sign-in and signed-in launch times and app versions. Automatic crash reporting is on by default for signed-in users. Reports include your Discord ID and limited diagnostic details. Raw logs, chat and memory dumps stay on your PC. To disable crash reports, open **Settings** and clear **Automatically send SGL and Splitgate crash reports**. See [diagnostics](https://github.com/SGLifers/SGL/blob/v0.6.11/docs/diagnostics.md) for details.

## Installation

Close Splitgate before updating so SGL can install the updated hosting bridge. Use the built-in updater or download **SGL.zip**, extract it into its own folder and launch **SGL.exe**. The Windows x64 executable is unsigned. SGL verifies the signed update manifest before installing an update.
