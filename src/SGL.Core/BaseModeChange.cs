using System.Text.Json.Nodes;

namespace SGL.Core;

public sealed record ModeTransfer(string Phase, string Label, string Before, string After, bool Edited)
{
    public bool Kept => Before == After;
    public string Description => $"{Phase} · {Label}   {Before}" + (Kept ? "" : $" → {After}");
}

public sealed record BaseModeChange(BaseMode Target, JsonObject Payload, IReadOnlyList<ModeTransfer> Changes)
{
    public static BaseMode? Identify(JsonObject mode) =>
        BaseModes.All.FirstOrDefault(b => b.Variant == (string?)mode["Variant"]);

    static string Display(JsonNode? value) => value is null ? "Unavailable" :
        value is JsonValue v && v.TryGetValue<bool>(out var flag) ? flag ? "On" : "Off" : value.ToString();

    static string Kit(string[]? items) => items == null ? "Base loadout" :
        string.Join(" / ", items.Select((id,i) => (string?)Configuration.Catalog[i == 2 ? "equipment" : "weapons"]!
            .AsArray().FirstOrDefault(item => (string?)item!["id"] == id)?["name"] ?? "Unknown item"));

    public static BaseModeChange Preview(JsonObject current, string destination)
    {
        var source = Identify(current) ?? throw new InvalidDataException("Unknown base mode.");
        var target = BaseModes.Find(destination);
        if (source == target) throw new InvalidDataException("Choose a different base mode.");
        var original = Configuration.New(source.Id);
        var next = Configuration.New(target.Id);
        next["Options"]!["CustomName"] = Configuration.Name(current);
        var phases = Configuration.Rules(current);
        var oldRules = Configuration.Rules(original);
        var newRules = Configuration.Rules(next);
        var fields = Configuration.Fields.OrderBy(f => (string?)f["id"] switch
            { "infiniteReserves" => -1, "weaponDrops" => 1, _ => 0 }).ToArray();
        var changes = new List<ModeTransfer>();

        // Context IDs belong to a single variant. Transfer only explicit editor
        // differences by phase and field, never the old mode's option graph.
        foreach (var phase in phases)
        {
            var oldPhase = oldRules.Single(r => r.Name == phase.Name);
            var dest = newRules.Single(r => r.Name == phase.Name);
            var kit = Configuration.Loadout(current, phase.Id);
            var stockKit = Configuration.Loadout(original, oldPhase.Id);
            bool editedKit = !(kit ?? []).SequenceEqual(stockKit ?? []);
            if (editedKit && kit != null && !GunGame.Supports(next))
            {
                try { Configuration.SetLoadout(next, kit, dest.Id); }
                catch (InvalidDataException) { /* Unrecognized items stay out of the new base. */ }
            }
            var resultingKit = Configuration.Loadout(next, dest.Id);
            if (editedKit || !(kit ?? []).SequenceEqual(resultingKit ?? []))
                changes.Add(new(phase.Name, "Starting loadout", Kit(kit), Kit(resultingKit), editedKit));

            if (GunGame.Supports(current))
            {
                var stages = GunGame.Read(current, phase.Id);
                changes.Add(new(phase.Name, "Gun Game progression", $"{stages.Count} stages", "Unavailable",
                    !JsonNode.DeepEquals(stages, GunGame.Read(original, oldPhase.Id))));
            }

            foreach (var field in fields)
            {
                var value = Configuration.Value(current, field, phase.Id);
                var stock = Configuration.Value(original, field, oldPhase.Id);
                if (value == null || JsonNode.DeepEquals(value, stock) || Configuration.Value(next, field, dest.Id) == null) continue;
                // Never let a phase-specific edit silently overwrite another phase.
                if (Configuration.IsShared(next, field, dest.Id) &&
                    phases.Any(p => !JsonNode.DeepEquals(value, Configuration.Value(current, field, p.Id)))) continue;
                if (editedKit && GunGame.Supports(next) && (string?)field["id"] == "loadoutsAllowLoadoutChangesDuringGameplay") continue;
                try { Configuration.Set(next, field, value.ToString(), dest.Id); }
                catch (InvalidDataException) { /* Report the actual resulting value below. */ }
            }
        }
        // Read back after dependent edits (e.g. infinite reserves disables drops).
        foreach (var phase in phases)
        {
            var oldPhase = oldRules.Single(r => r.Name == phase.Name);
            var dest = newRules.Single(r => r.Name == phase.Name);
            foreach (var field in fields)
            {
                var value = Configuration.Value(current, field, phase.Id);
                if (value == null) continue;
                var result = Configuration.Value(next, field, dest.Id);
                bool edited = !JsonNode.DeepEquals(value, Configuration.Value(original, field, oldPhase.Id));
                if (!edited && JsonNode.DeepEquals(result, value)) continue;
                if (phase != phases[0] && Configuration.IsShared(current, field, phase.Id)
                    && (result == null || Configuration.IsShared(next, field, dest.Id))) continue;
                string label = (string?)field["ui"]?["label"] ?? (string)field["label"]!;
                changes.Add(new(phase.Name, label, Display(value), JsonNode.DeepEquals(value,result) ? Display(value) : Display(result), edited));
            }
        }
        return new(target, next, changes);
    }
}
