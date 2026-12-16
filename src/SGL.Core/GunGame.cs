using System.Text.Json.Nodes;

namespace SGL.Core;

// Keep the entire native kit together when moving it, including unfamiliar grants.
public static class GunGame
{
    public const string Option = "/Script/PortalWarsGunGame.PortalWarsGameOptions_GunGame";
    const string Primary = "LoadoutSlot.Primary.Weapon", Equipment = "LoadoutSlot.Equipment";
    const string Score = "/Script/GameFramework1047.GF1047GameOptions_ScoreLimit";
    const string Prefix = "LoadoutItem:";
    public const int MaxStages = 999; // Editor bound matches the adjustable score limit.
    public static bool Supports(JsonObject mode) => mode["Variant"] is JsonValue v && v.TryGetValue<string>(out var variant)
        && variant == "PortalWarsGameVariant:GV_GunGame_FFA_Default";
    static Dictionary<string, string> Catalog(string key) => Configuration.Catalog[key]!.AsArray()
        .ToDictionary(n => (string)n!["name"]!, n => Prefix + (string)n!["id"]!);
    static readonly Dictionary<string, string> Weapons = Catalog("weapons"), Items = Catalog("equipment");
    public static readonly string[] WeaponNames = Weapons.Keys.Order().ToArray();
    public static readonly string[] EquipmentNames = Items.Keys.Order().ToArray();
    static JsonObject Options(JsonObject mode, string phase)
    {
        if (!Supports(mode) || !Configuration.Rules(mode).Any(r => r.Id == phase))
            throw new InvalidDataException("Select a Gun Game rule phase.");
        return mode["Options"]!["OptionMap"]![phase]!["Options"]!.AsObject();
    }
    public static JsonArray Read(JsonObject mode, string phase)
    {
        if (Options(mode, phase)[Option]?["Kits"] is not JsonArray kits)
            throw new InvalidDataException("This phase has no editable Gun Game stages.");
        Validate(kits);
        return kits.DeepClone().AsArray();
    }
    static void Validate(JsonArray kits)
    {
        if (kits.Count is < 1 or > MaxStages || kits.Any(k => k is not JsonObject kit || kit["itemsToGrant"] is not JsonObject))
            throw new InvalidDataException($"Expected 1–{MaxStages} Gun Game stages with item grants.");
    }
    public static int? Limit(JsonObject mode, string phase) =>
        Options(mode, phase)[Score] is JsonObject score && (bool?)score["bEnabled"] == true &&
        int.TryParse(score["ScoreLimit"]?.ToJsonString(), out int value) ? value : null;
    public static void Save(JsonObject mode, string phase, JsonArray kits, bool matchLimit = false)
    {
        Validate(kits);
        var options = Options(mode, phase);
        if (options[Option]?["Kits"] is not JsonArray old)
            throw new InvalidDataException("Missing Gun Game progression.");
        if (matchLimit && (options[Score] is not JsonObject limit || limit["ScoreLimit"] == null))
            throw new InvalidDataException("Missing score limit settings.");
        // Preserve disabled or intentionally different limits unless the host explicitly syncs.
        bool sync = matchLimit || (old.Count != kits.Count && Limit(mode, phase) == old.Count);
        foreach (string id in Configuration.PhaseContextIds(mode, phase))
        {
            var target = mode["Options"]!["OptionMap"]![id]!["Options"]!.AsObject();
            if (target[Option] is JsonObject rules && rules["Kits"] != null)
                rules["Kits"] = kits.DeepClone();
            if (sync && target[Score] is JsonObject score && score["ScoreLimit"] != null)
            {
                score["ScoreLimit"] = kits.Count;
                if (matchLimit) score["bEnabled"] = true;
            }
        }
    }
    public static string Name(JsonNode kit, bool equipment)
    {
        string? id = (string?)kit["itemsToGrant"]![equipment ? Equipment : Primary];
        if (id == null) return equipment ? "None" : "Fists";
        return (equipment ? Items : Weapons).FirstOrDefault(p => p.Value == id).Key ?? $"Unknown ({id})";
    }
    public static void SetItem(JsonNode kit, string name, bool equipment)
    {
        var grants = kit["itemsToGrant"]!.AsObject();
        string slot = equipment ? Equipment : Primary;
        // The game's final fists stage omits the primary slot.
        if (name == (equipment ? "None" : "Fists")) grants.Remove(slot);
        else if ((equipment ? Items : Weapons).TryGetValue(name, out string? id)) grants[slot] = id;
        else throw new InvalidDataException("Unknown Gun Game item.");
    }
    public static JsonArray Default()
    {
        var mode = Configuration.New("gun-game");
        return Read(mode, Configuration.Rules(mode)[0].Id);
    }
    public static JsonArray AllGuns()
    {
        var stock = Default();
        var names = stock.Select(k => Name(k!, false)).Concat(Weapons.Keys)
            .Except(["Fubar", "BFB", "Fists"]).Concat(["Fubar", "BFB", "Fists"]);
        var result = new JsonArray();
        foreach (string name in names)
        {
            var kit = stock[0]!.DeepClone();
            SetItem(kit, name, false);
            result.Add(kit);
        }
        return result;
    }
}
