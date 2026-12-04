# SGL 0.6.7

Collect seven additional postgame statistics for hosted matches: assists, shots fired, hits, precision hits, reloads, portals fired and portals placed. The community statistics service and dashboard already support these fields.

The collector reads the verified game build once at postgame. It submits bounded, named weapon contexts and counts; raw memory addresses, runtime name indices and local diagnostics stay on the host PC. Missing counters remain unknown, explicit zero stays zero, and bots do not contribute to player totals. Corrections and retries preserve the existing single-match accounting.

## Collector setup

1. Update SGL.
2. Close Splitgate, then choose **Settings → Install/update local scoreboard collector**.
3. Reopen Splitgate. Open a hosted lobby with **Collect stats** enabled, or choose **Resume collection** for a restored lobby before starting a new match.

The existing installer creates backups. Hosts already using collector `0.6.0-native-counters` from the verified preview have the required collector files.

## Validation limits

Arena Royale's additional Biome context is still pending fresh-match end-to-end validation. That separate projection change and the unverified Gun Game native-kills pilot are excluded from this release. Ordinary supported Arena Royale scoreboard fields and Royale Wins continue to work. Gun Game captures without a Kills column continue to show unknown kills.

Existing installations receive 0.6.7 through the signed automatic-update feed. The Windows executable remains unsigned; the full manual package is SGL.zip.
