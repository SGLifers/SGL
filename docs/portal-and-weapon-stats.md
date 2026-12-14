# Quick-swap kills, portal kills and native weapon kills

Collector preview: `1.9.1-portal-weapons` on Windows x64 build `3.1-643074`.

The existing bounded postgame reader adds optional tags `GameStats.Player.QuickSwapKills` and `GameStats.Medal.PortalSuicideKill`. Portal kills mean sending an enemy through a portal to their death, as requested. They remain distinct from portal-flank and through-portal shots. Both native names were resolved using `FNAME_Find` in the running game. Positive gameplay counts for these two additions still need verification.

The `nativeMatchStats` extension supplies `quickSwapKills` and `portalKills`. A single match scope is accepted, or disjoint weapon scopes with identical nonweapon dimensions. Duplicate scopes and mixtures of a global aggregate with per-weapon counts are rejected. Runtime indices and weapon identities are omitted from the resulting match totals. Missing values remain unknown; explicit zero remains zero. Old collectors remain compatible.

Native `GameStats.Player.Kills` weapon entries are now preserved for every validated mode. This does not expand the whole-player kill fallback: only the existing verified Gun Game layout can fill an omitted Kills column. Other modes retain their displayed scoreboard source.

The service publishes native weapon kills when their sum agrees with the displayed total, or their sum plus explicit native assists agrees with an elimination-style displayed total. The latter behavior was observed in a saved Classic Team Deathmatch capture: five positive weapon-kill rows reconciled, including two rows whose displayed Kills included assists. A player with no native kill entry remains unknown; no per-weapon zeros are invented. Unreconciled kills are withheld while other weapon counters remain available.

These changes add no hooks, memory writes or recurring active-match reads. No diagnostic capture is uploaded. Tests cover optional-tag compatibility, context overlap, duplicate scopes, explicit zero, mode-independent weapon evidence, kill/assist reconciliation, revisions and public views. Cross-mode gameplay validation and positive quick-swap/portal-kill counts remain follow-up checks.
