using System.Text.Json;
using System.Text.Json.Nodes;

namespace SGL.Core;

public sealed record HostingModeReference(string Name, string Source)
{
    internal string Selector => Source switch
    {
        "Official" => HostingRotationEditor.OfficialModes[Name],
        "Custom" => Name,
        _ => throw new InvalidOperationException("Draw a faction before selecting this mode.")
    };
}

/// <summary>Independent edit session. Each pool links its checked modes to its checked maps.</summary>
public sealed class HostingRotationEditor
{
    // Selectable GameMapViewModels (AuthoredAssetInfo.AssetName) and GameModeViewModels
    // on the verified P2P build. The Lab has no editable advanced-settings template.
    public static readonly IReadOnlyList<string> OfficialMaps =
        Array.AsReadOnly(JsonSerializer.Deserialize<string[]>(Modes.Resource("hosting-maps.json"))!);
    public static readonly IReadOnlyDictionary<string, string> OfficialModes = BaseModes.All
        .Select(b => (b.Name, b.Variant)).Append(("The Lab", "PortalWarsGameVariant:GV_Creative"))
        .ToDictionary(pair => pair.Item1, pair => pair.Item2, StringComparer.OrdinalIgnoreCase);

    public sealed record Choice(string Name, string Source, string Detail = "", string FileId = "")
    {
        public string Key { get; internal set; } = "";
        public HashSet<Pool> Pools { get; } = [];
        public bool Ambiguous { get; init; }
    }
    public sealed class Pool(string name) { public string Name { get; set; } = name; }

    public List<Pool> Pools { get; } = [];
    public List<Choice> Gamemodes { get; } = [];
    public List<Choice> Maps { get; } = [];
    readonly HashSet<Choice> unassigned = [];
    readonly HostingRotation original;
    static readonly StringComparer Ignore = StringComparer.OrdinalIgnoreCase;

    public HostingRotationEditor(HostingRotation rotation, GameSnapshot installed, bool blank = false)
    {
        original = blank ? new() : rotation;
        Pools.AddRange(original.MapLists.Keys.Select(name => new Pool(name)));
        if (blank) Pools.Add(new("Map list 1"));

        foreach (var name in OfficialModes.Keys) Gamemodes.Add(new(name, "Official"));
        foreach (var name in new[] { "SWAT", "Shotty Snipers Team" })
            Gamemodes.Add(new(name, "Group", "Random faction · 1 of 3"));
        foreach (var group in installed.Modes.GroupBy(m => m.Name, Ignore))
            Gamemodes.Add(new(group.Key, "Custom", group.Count() > 1 ? "Duplicate name · rename in Gamemodes" : "") { Ambiguous = group.Count() > 1 });

        var community = (installed.Manifest["Files"] as JsonArray ?? []).OfType<JsonObject>()
            .Where(f => (string?)f["ContentType"] == "MapCreator"
                && (f["Saves"] as JsonArray)?.OfType<JsonObject>().Any(s => (string?)s["SaveId"] == "custom-map") == true)
            .Select(f => (string?)f["FileId"]).ToHashSet(Ignore);
        foreach (var name in OfficialMaps) Maps.Add(new(name, "Official"));
        foreach (var group in installed.Maps.GroupBy(m => m.Name, Ignore))
            foreach (var m in group)
                Maps.Add(new(m.Name, community.Contains(m.Id) ? "Community" : "Me",
                    group.Count() > 1 ? $"{m.Author} · {m.Id}" : m.Author, m.Id));

        // Resolve old text entries by the same precedence used when drawing. Never
        // substitute a same-named installed item for an explicitly pinned entry.
        foreach (var key in original.Gamemodes)
        {
            var pin = original.ModeReferences.GetValueOrDefault(key);
            var candidate = pin != null
                ? Gamemodes.Find(c => c.Source == pin.Source && Ignore.Equals(c.Name, pin.Name))
                : Gamemodes.Find(c => c.Source == "Custom" && Ignore.Equals(c.Name, key))
                    ?? Gamemodes.Find(c => c.Source == "Group" && (Ignore.Equals(c.Name, key)
                        || HostingRotation.FactionModes(key).Count > 0 && HostingRotation.FactionModes(c.Name)[0] == HostingRotation.FactionModes(key)[0]))
                    ?? Gamemodes.Find(c => c.Source == "Official" && Ignore.Equals(c.Name, HostingRotation.CopyModeName(key)));
            var entry = AssignKey(Gamemodes, candidate, key);
            foreach (var pool in Pools.Where(p => original.Assignments.GetValueOrDefault(key, []).Contains(p.Name))) entry.Pools.Add(pool);
            if (entry.Pools.Count == 0) unassigned.Add(entry);
        }
        foreach (var key in original.MapLists.Values.SelectMany(x => x).Distinct(Ignore))
        {
            var pin = original.MapReferences.SingleOrDefault(p => Ignore.Equals(p.Key, key)).Value;
            Choice? candidate;
            if (pin != null)
                candidate = Maps.Find(c => pin.FileId.Length == 0 ? c.Source == "Official" && Ignore.Equals(c.Name, pin.Name) : Ignore.Equals(c.FileId, pin.FileId));
            else
            {
                var exact = Maps.Where(c => c.Source != "Official" && Ignore.Equals(c.Name, key)).ToArray();
                candidate = exact.Length == 1 ? exact[0] : exact.Length > 1 ? null : Maps.Find(c => c.Source == "Official" && Ignore.Equals(c.Name, key));
                if (candidate == null && exact.Length == 0)
                {
                    var name = key == "Template of Abaddon" ? "Temple of Abaddon" : key;
                    var prefixed = Maps.Where(c => Ignore.Equals(c.Name, "[P] " + name) || Ignore.Equals(c.Name, "[Community] " + name)).ToArray();
                    if (prefixed.Length == 1) candidate = prefixed[0];
                }
            }
            var entry = AssignKey(Maps, candidate, key);
            foreach (var pool in Pools.Where(p => original.MapLists[p.Name].Contains(key, Ignore))) entry.Pools.Add(pool);
        }
        CompleteKeys(Gamemodes);
        CompleteKeys(Maps);
    }

    static Choice AssignKey(List<Choice> choices, Choice? choice, string key)
    {
        if (choice == null || choice.Key.Length != 0)
        {
            choice = new(key, "Other", "Existing entry · check availability");
            choices.Add(choice);
        }
        choice.Key = key;
        return choice;
    }

    static void CompleteKeys(List<Choice> choices)
    {
        var used = choices.Select(c => c.Key).ToHashSet(Ignore);
        foreach (var choice in choices.Where(c => c.Key.Length == 0))
        {
            string key = choice.Name;
            for (int n = 1; !used.Add(key); n++)
            {
                string suffix = n == 1 ? $" ({choice.Source})" : $" ({choice.Source} {n})";
                key = choice.Name[..Math.Min(choice.Name.Length, 120 - suffix.Length)] + suffix;
            }
            choice.Key = key;
        }
        choices.Sort((a,b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name));
    }

    public HostingRotation Build()
    {
        var result = new HostingRotation();
        var names = new HashSet<string>(Ignore);
        foreach (var pool in Pools)
        {
            string name = HostingRotation.Name(pool.Name);
            if (!names.Add(name)) throw new InvalidOperationException("Give each map list a unique name.");
            var maps = Maps.Where(m => m.Pools.Contains(pool)).ToArray();
            if (maps.Length == 0) throw new InvalidOperationException($"Select at least one map for {name}.");
            result.MapLists[name] = maps.Select(c => c.Key).ToList();
            foreach (var map in maps)
            {
                if (map.Source != "Other") result.MapReferences[map.Key] = new(map.Name, map.FileId);
                else if (original.MapReferences.SingleOrDefault(p => Ignore.Equals(p.Key, map.Key)).Value is {} old)
                    result.MapReferences[map.Key] = old;
            }
        }
        foreach (var mode in Gamemodes)
        {
            var links = Pools.Where(mode.Pools.Contains).Select(p => p.Name.Trim()).ToList();
            if (links.Count == 0 && !unassigned.Contains(mode)) continue;
            if (mode.Ambiguous && links.Count > 0) throw new InvalidOperationException($"Rename duplicate copies of {mode.Name} in Gamemodes first.");
            result.Gamemodes.Add(mode.Key);
            result.Assignments[mode.Key] = links;
            if (mode.Source != "Other") result.ModeReferences[mode.Key] = new(mode.Name, mode.Source);
            else if (original.ModeReferences.TryGetValue(mode.Key, out var old)) result.ModeReferences[mode.Key] = old;
        }
        if (!result.Assignments.Values.Any(l => l.Count > 0)) throw new InvalidOperationException("Link at least one gamemode to a map list.");
        result.Validate();
        return result;
    }
}
