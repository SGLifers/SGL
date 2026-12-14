# Match MVPs, headshot kills and teabags

Collector preview: `1.9.0-match-stats`, Windows x64 build `3.1-643074`.

The existing final-postgame native-store reader now includes these optional tags:

| Native tag | Public field | Evidence |
| --- | --- | --- |
| `GameStats.Medal.PrecisionKill` | `combat.headshot_kills`; per-weapon `headshotKills` | Five positive bot entries observed in a hosted TDM match on Abyss. Individual headshot kills were not independently counted. |
| `GameStats.Player.MVP.Match` | `performance.mvps` | One positive entry matched the current game state's MVP component selection. |
| `GameStats.Player.MVP.Team` | `performance.team_mvps` | One positive entry per team in the same match. |
| `GameStats.Player.BestOnTeam` | `performance.best_on_team` | Positive entries agreed with the team MVP recipients in that trial; the two native counters remain separate. |
| `GameStats.Player.Teabags` | `social.teabags` | Existing native name and related character registration function identified. A positive gameplay count has not yet been verified. |

This reuses bounded, stable final-postgame reads. It adds no active-match polling, hooks or stat writes. Missing optional tags do not disable the original seven counters. Bots remain excluded from public player statistics. Local diagnostic bot matches were not uploaded.

Headshot kills retain weapon scope and are separate from precision hits. The other four counters require a single player/match context without a weapon. Team, mode, map, faction and any platform/biome dimensions must agree; duplicate or conflicting scopes are rejected. Awards are bounded to zero or one per player, with service validation of one match MVP and one team award per team. Incompatible optional evidence is omitted without losing the scoreboard.

An absent tag is unknown, including an absent MVP entry on a nonwinning player. Explicit native zero remains zero. No values are reconstructed from score order, precision hits or historical leaderboard totals. Native win-like tags returned positive values for both teams in the diagnostic forced draw, so those tags were not added as an alternative win source.

The service accepts `nativeMatchStats` using profile `gf1047-match-counts-v1` and the existing readable context dimensions. Wire data excludes runtime addresses, FName indices and context fingerprints. Existing observations remain valid; retained observations without these counters cannot be backfilled with invented values.

The dashboard exposes the new metrics in Raw Stats, individual player overviews and expanded match scoreboards. Per-weapon tables also include headshot kills. Collection evidence above is limited to the observed TDM scenario; other modes, round resets and a positive teabag count need further gameplay verification.
