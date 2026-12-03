# Native counter verification pilot

This document records the historical local pilot. The accepted counters are now integrated in [native statistics](native-statistics.md); its upload rules supersede the local-only pilot policy below.

This preview collects local evidence for assists, shots fired, hits, precision hits, reloads, portals fired and portals placed. It does not add these values to community totals. Scope and counter semantics must be verified before enabling public statistics.

## Launch and setup

Launch the preview with `--native-counter-pilot --no-update`. The prepared preview shortcut supplies both arguments. Close Splitgate before using Settings → Install/update local scoreboard collector, then restart the game. This installs collector `0.5.1-counter-pilot` through the existing backup/receipt flow. It does not replace the UE4SS runtime.

Host a new match with Collect stats enabled. Collection remains limited to final authoritative postgame captures. Joining someone else's lobby does not expose the host's full native stat store. In-progress recovery and periodic gameplay sampling are not added.

Natural timed team ties using `Experience.Outcome.Tie.AllParticipants` and `Experience.OutcomeReason.Timeout.Normal` are eligible for local capture when every scored team is listed once and team scores agree. The native tag is preserved. Cloud scoreboard upload remains disabled for this outcome until its contract supports the tag.

The first 60-second Cadence test exposed this missing outcome case: automatic capture was skipped, and the subsequent manual read found that the postgame phase had cleared. No native counts were recovered or verified from that trial. Repeat the controlled test with the corrected preview; no historical recovery is performed.

The second trial attached the scoreboard but could not obtain native locators: PlayerState:GetWorld() is unavailable in this runtime. Version 0.5.1 verifies the exact native World in the bounded Level/World ownership chain when GetWorld is unavailable. A valid but different GetWorld still rejects the object. Locator metadata and the read-only native map reader were checked against a live menu PlayerState; that diagnostic has no match counters and does not verify gameplay counts. Install the updated collector before another controlled trial.

## Local evidence

Open local match records in Settings or Hosting. Each combined JSON record retains the experimental evidence at `scoreboard.capture.nativeCounters`. Every player row has separately named stat entries, their context identifiers and context key/value FName indices. Indices are scoped to that game runtime; they are not portable identities. Multiple contexts are retained separately and never summed. Missing tags remain missing; they do not become zero.

The Lua reader supplies bounded world-bound player locators, reflected context metadata and FName indices resolved from the seven existing tag strings using `FNAME_Find`. SGL then opens the pinned game process with VM_READ and QUERY_LIMITED_INFORMATION only. The reader validates object identity and known field anchors, sparse allocation flags, key/value metadata, bounds, finite integer values and stable before/after reads. A failure leaves ordinary scoreboard collection intact and records experimental data as unavailable.

All experimental values, contexts, locators and addresses are excluded from cloud upload projections. The pilot adds no native function hook, custom property, game-memory write, DLL injection or continuous scoreboard polling.

## Verification sequence

### First successful controlled trial: December 2, 2026

Collector 0.5.1 automatically captured the naturally completed solo TDM trial on Abyss. The host reported ten Cadence shots, one completed reload and two successful portal placements. Native entries matched exactly: ShotsFired 10, Reloads 1, PortalsFired 2 and PortalsPlaced 2. Assists, Hits and PrecisionHits were absent, not established zeros.

Read-only name resolution in the same runtime identified eight context dimensions: Player.Team, Player.Platform, Match.GameMode, Match.VariantCategory, Match.Map, Match.MapCategory, Event.Weapon and Player.Faction, each under `GameStatsContext`. Shot/reload entries identify Cadence (`loadoutItem:706B0E254A33CC7E50D537B0C3C004DF`); portal entries identify the portal launcher (`DependentLoadoutItem:4D03CE0C4BBF47170EAC59B50990D25F`). The entries differed only in Event.Weapon in this trial. Named context metadata does not yet establish reset behavior across lives, rounds or weapon changes.

Raw local evidence and the comparison are retained under ignored `artifacts/native-counters-20261202/`; no player values or runtime indices are committed. This confirms the four controlled counts for one scenario, not full semantics or public-metric readiness. Subsequent tests will use bots only: body/precision hits first, then a teammate-assisted elimination.

### Controlled body/precision trial: December 2, 2026

The host reported three Cadence body hits, two head hits, no misses or deaths, and one completed reload. Automatic capture returned ShotsFired 5, Hits 5, PrecisionHits 2 and Reloads 1 in the same Cadence context. Thus total Hits includes the two precision hits in this trial. The fresh match ran in the same game runtime as the prior ten-shot trial and returned five shots rather than a cumulative fifteen; this does not establish reset behavior across lives or rounds within one match.

The host had no Assists entry. Positive Assists entries were captured for six bots, demonstrating availability without independently validating their individual assist events. No assist-medal code was present in the parsed log. The user accepted these bot observations as sufficient initial assist validation; an additional controlled human assist trial is not required for this stage.

The raw capture and comparison are retained as ignored `body-precision-test.json` and `body-precision-test-summary.json` alongside the first-trial artifacts. Six requested counters have matching controlled player observations. Assists has positive observed bot values accepted by the user. This completes initial verification of the seven-counter extraction; context/reset behavior and other weapons are not exhaustively tested. Acceptance is recorded separately in ignored `verification-accepted.json`. No cloud metric projection, historical backfill or public release is performed by this verification step.

Start with a short hosted match using one weapon that fires one projectile per shot. Record the weapon and ammo settings, shots deliberately missed, body hits, precision hits, reloads, portal shots and successful portal placements. Avoid deaths and weapon switching in the first trial. Finish the match and remain in postgame for a few seconds.

Compare those counts with each captured context. Subsequent trials should add a weapon switch, a death/respawn and a round boundary to establish which entries represent a match, life, round or weapon. Assists require a controlled teammate-assisted elimination and comparison against the game's own feedback. Do not equate an assist medal, precision hit or failed portal shot with a different statistic without observing it.

No public release or historical backfill is part of this verification pilot. Existing verified scoreboard metrics continue using the normal upload path.
