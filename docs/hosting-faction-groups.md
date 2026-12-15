# Faction groups in SpinGate

`SWAT` and `Shotty Snipers Team` each remain one entry in the rotation. After choosing the parent mode and compatible map, SpinGate draws one of three equally likely native presets: Aeros, Meridian or Sabrask. Three faction variants do not add three entries to the main draw. The cooldown and map-list assignments continue to use the parent mode.

The selected faction appears in the spin result and copied game-menu name. Lobby creation and Next match retain its exact native variant ID; they do not redraw the faction or resolve it back to Aeros. A one-third chance is an independent draw, so a faction can repeat on separate appearances of the parent mode.

Existing saved rotations work without migration. `Swat`/`SWAT`/`Team SWAT` and `Shotty Snipers Team`/`Team Shotty Snipers` are recognized family labels. Exact variant names, such as `Team SWAT (Sabrask)` or `Team Shotty Snipers (Powers)`, remain fixed selections. Powers is not an additional child in the three-faction group. Explicitly installed custom modes with the same parent name retain their custom rules and are not replaced with native presets.

No collector, game restart, cloud update or probability change to the parent draw is required. Core checks cover all three child slots, parent weighting and cooldown behavior, fixed variants and custom-mode precedence. Desktop checks verify that Next match sends the selected faction's exact native variant.
