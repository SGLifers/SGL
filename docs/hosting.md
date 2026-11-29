# Hosting

Hosting is the first tab in SGL 0.6.0. It combines the SpinGate spinner with explicit Open Lobby and Close Lobby controls for Discord announcements.

## SpinGate

The spinner is a native port of [SpinGate](https://github.com/djcowchaser/SpinGate)'s spinner. It works offline and requires no Discord account. **Original** and **Quick Play** retain the existing built-in gamemode pools, map lists and compatible assignments, including simulation maps for Takedown.

Select a preset and choose **Spin**. Only gamemodes with assigned maps participate. A mode avoids its most recent half-pool of draws; maps share a global cooldown across overlapping lists. If unequal overlapping pools temporarily exhaust their cooldown, the oldest eligible map is used. One-item pools remain usable. **Copy gamemode** retains SpinGate's in-game menu-name overrides for Team Deathmatch and Takedown. Spin chooses a result; it does not change or install content in the running game.

Expand **Configure rotation** to copy/delete presets, restore a built-in preset, edit gamemodes and map lists, and link each mode to one or more lists. Unlinked modes do not participate. You can add installed gamemode names or use installed map names as a list; assign compatible links explicitly. Saved changes reset rotation history. Settings persist in `%LOCALAPPDATA%/SGL/Hosting/rotations.json`, with the previous file kept as `rotations.json.previous`. Browser-saved SpinGate presets are not imported automatically.

## Gamemode and Map

**Gamemode** and **Map** appear side by side. Each independently starts on **Unset** and has the same three options:

- **Unset** omits that line from the Discord embed.
- **SpinGate** uses that field from the most recent spinner result. After Open Lobby, **Spin** updates fields set to SpinGate on the existing announcement.
- **Custom** shows a text input, up to 120 characters. A spin preserves this value.

Use **Update details** to apply a Custom edit, remove a line with Unset, or retry an update. Typing and changing the selectors do not publish. If neither field uses SpinGate, spinning stays local. Spinning before opening or after closing also stays local. The lobby's name and code remain locked until it closes. Signing in as another account resets both selectors to Unset and clears both text inputs. Updates retain the same announcement and do not consume the daily new-lobby allowance. Discord details use consecutive lines without blank lines.

## Lobby announcements

SGL connects to the deployed [SGL Discord Bot](https://github.com/SGLifers/SGL-Discord-Bot). Hosts sign in with Discord and must have one of the configured host roles. Announcements target the configured community server and channel. No bot token or AWS credential is stored in the desktop application.

After connection, sign in with Discord, optionally enter a lobby name, then enter or paste your six-character lobby code. Choose **Open Lobby** to post the announcement to Discord. Typing and changing tabs never send a message. Spin updates an existing open announcement only for fields set to SpinGate. The code accepts letters or digits and is normalized to uppercase. Names are limited to 80 characters on one line. The bot verifies the SGL session, server membership and configured host role/allowlist before posting to the operator-selected channel.

Choose **Close Lobby** when you finish hosting. The bot edits the original announcement to say the lobby is closed, preserving its name and code. It does not create a second Discord post. These buttons manage announcements; they do not create or close the lobby in Splitgate. Closing remains available during the new-announcement cooldown and does not consume the daily opening limit. The name and code are locked while the lobby is open. Map and gamemode remain editable through Update details. All fields are locked during a request. Close the lobby before changing its name/code or reopening it.

After restarting SGL or signing in, SGL checks the cloud for your most recent open announcement from the last 24 hours. It restores the name, code, gamemode, map and original announcement identity. **Update details**, **Spin** and **Close Lobby** continue editing that same message. Reconnecting never posts another message. Use **Reconnect lobby** to retry an unavailable lookup. Other hosts cannot recover or edit your announcement.

SpinGate versus Custom selections and the Collect stats preference are cached locally, without credentials, and restored only when they match the cloud announcement identity. On a different computer, existing gamemode/map values become Custom. Signing out or switching accounts clears the view and cancels pending client work; it does not close announcements already received by the service. A deleted announcement is treated as already closed when updated or closed.

Announcement writes are sent only by button clicks; startup recovery is a read-only request. If a request fails, review the status and retry the same button after any displayed wait. Retries retain their request identity to avoid duplicates. A close retry stays bound to the original announcement even if the same code is reopened. An uncertain open delivery requires channel review and cannot be blindly retried outside the service's two-minute nonce window.

## Statistics collection

**Collect stats** is checked by default for a new lobby. A successful Open Lobby arms account-bound game-log collection; it waits for the next authoritative match rather than importing a match already in progress. Closing, signing out or switching accounts stops collection. A Close Lobby request stops it immediately, including when the network request fails.

The optional read-only scoreboard collector is installed from Settings. It adds one final postgame scoreboard to a local combined match record, continues across successive matches, and skips intermissions. Cloud-enabled builds queue a separate bounded scoreboard observation for supported TDM, FFA, KOTH, Takedown and Arena Royale matches; the original game-log payload stays unchanged. The server maps labeled cells, resolves reviewed Discord aliases and excludes bots. See [scoreboard setup and limitations](scoreboard-local-preview.md).

Expand **Collection status** to see collection activity, scoreboard collector readiness, queued uploads, observations awaiting publication, and published observations. The last local match shows its mode, map, recorded time and separate game-log/scoreboard delivery states. Authorization problems, capture failures, review requirements and unreadable journals remain visible. A match can produce two observations, so upload counts are not match counts. **Refresh status** reads local records without requesting a capture or submitting statistics.

Recovering an open announcement leaves statistics paused. Choose **Resume collection** (or **Start collection** after an opt-out) to send queued observations, refresh publication receipts and collect subsequent matches. Matches already underway when SGL starts are not imported. Until collection resumes, receipt labels represent the last known cloud result. Use **Collector setup** for installation settings or **Open local match records** to inspect retained records.

## Deployment handoff

Deploy/configure the separate bot using its README. It runs on demand through AWS Lambda and Discord REST, without an always-on Gateway connection. It defaults to announcements disabled until the operator configures the bot secret, destination and permitted hosts. Configure the bot token through its local secret-setup script; do not paste it into SGL or chat.

After deployment, use its public `ApiUrl` output:

```powershell
./scripts/configure-hosting.ps1 -ApiUrl https://YOUR_API.execute-api.us-west-2.amazonaws.com
```

The script validates HTTPS and the health response, then writes `src/SGL.Core/Data/hosting-service.json`. Rebuild/publish SGL to connect all hosts. The connected test build uses the test-server endpoint; the default source configuration remains empty until a public rollout is requested.

## Verification

Core tests verify pools, compatibility, cooldowns, persistence, lobby validation and the HTTP contract. Desktop checks verify explicit Open/Close actions, no typing-time messages or automatic retries, locked open-lobby details, reopening with a fresh identity, account/session switches, stable manual retry identity, canceled/stale responses, disabled deployment state, configuration edits and narrow layout. All use isolated files and mocked HTTP. Existing map/mod/gamemode checks remain required. A real-channel pilot is an operator step after deployment.
