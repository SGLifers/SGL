using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace SGL.Core;

public sealed record HostingMapReference(string Name,string FileId);

public sealed class HostingRotation
{
    // Imported duplicate downloads can keep a numeric suffix. These identities
    // are only compared to native lobby entries, never used to construct paths.
    internal static bool ValidMapId(string id)
    {
        if (id.Length is < 1 or > 180) return false;
        int suffix = id.LastIndexOf('(');
        if (suffix < 0) return Maps.ValidId(id);
        return Regex.IsMatch(id[suffix..], @"^\([0-9]+\)\z") && Maps.ValidId(id[..suffix]);
    }
    public List<string> Gamemodes { get; set; } = [];
    public Dictionary<string, List<string>> MapLists { get; set; } = [];
    public Dictionary<string, List<string>> Assignments { get; set; } = [];
    public Dictionary<string,HostingMapReference> MapReferences {get;set;}=[];
    public Dictionary<string,HostingModeReference> ModeReferences {get;set;}=[];
    static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };
    public HostingRotation Copy() => JsonSerializer.Deserialize<HostingRotation>(JsonSerializer.Serialize(this, Options), Options)!;
    public static Dictionary<string, HostingRotation> Defaults() => Read(Modes.Resource("hosting-rotations.json"));
    public static Dictionary<string, HostingRotation> Read(string json)
    {
        if (json.Length > 2_000_000) throw new InvalidDataException("Rotation settings are too large.");
        var result = JsonSerializer.Deserialize<Dictionary<string, HostingRotation>>(json, Options) ?? throw new InvalidDataException("No rotations.");
        if (result.Count is < 1 or > 64) throw new InvalidDataException("Keep between 1 and 64 rotation presets.");
        foreach (var preset in result) { Name(preset.Key); preset.Value.Validate(); }
        return result;
    }
    public static string Write(Dictionary<string, HostingRotation> presets) { Read(JsonSerializer.Serialize(presets, Options)); return JsonSerializer.Serialize(presets, Options); }
    public static string Name(string text)
    {
        string name = text.Trim();
        if (name.Length is < 1 or > 120 || name.Any(char.IsControl)) throw new InvalidDataException("Use a name between 1 and 120 characters, without control characters.");
        return name;
    }
    public static List<string> Lines(string text) => text.Split('\n').Select(s => s.Trim()).Where(s => s.Length > 0).Select(Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    public void Validate()
    {
        if (Gamemodes == null || MapLists == null || Assignments == null || MapReferences==null || ModeReferences==null || ModeReferences.Count>2048 || Gamemodes.Count is < 1 or > 2048 || MapLists.Count is < 1 or > 100 || Assignments.Count > 2048 || MapReferences.Count>5000) throw new InvalidDataException("Invalid rotation pools.");
        foreach (var name in Gamemodes) Name(name);
        if (Gamemodes.Distinct(StringComparer.OrdinalIgnoreCase).Count() != Gamemodes.Count) throw new InvalidDataException("Duplicate gamemodes.");
        foreach (var list in MapLists)
        {
            Name(list.Key);
            if (list.Value == null || list.Value.Count is < 1 or > 5000 || list.Value.Distinct(StringComparer.OrdinalIgnoreCase).Count() != list.Value.Count) throw new InvalidDataException("Map lists need 1–5000 unique map names.");
            foreach (string map in list.Value) Name(map);
        }
        foreach (var link in Assignments)
            if (!Gamemodes.Contains(link.Key) || link.Value == null || link.Value.Any(k => !MapLists.ContainsKey(k))) throw new InvalidDataException("Rotation links reference missing modes or map lists.");
        if(MapReferences.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=MapReferences.Count)throw new InvalidDataException("Duplicate custom map bindings.");
        foreach (var (key, map) in MapReferences)
        {
            Name(key);
            if (map?.FileId == null || (map.FileId.Length == 0 ? !HostingRotationEditor.OfficialMaps.Contains(map.Name) : !ValidMapId(map.FileId)))
                throw new InvalidDataException("Invalid map identity.");
            Name(map.Name);
        }
        foreach (var (key, mode) in ModeReferences)
        {
            Name(key);
            if (mode == null || mode.Source switch
                {
                    "Official" => !HostingRotationEditor.OfficialModes.ContainsKey(mode.Name),
                    "Group" => FactionModes(mode.Name).Count == 0,
                    "Custom" => mode.Name.StartsWith("PortalWarsGameVariant:", StringComparison.Ordinal),
                    _ => true
                }) throw new InvalidDataException("Invalid gamemode identity.");
            Name(mode.Name);
        }
    }
    public void AddContent(IEnumerable<string> selectedModes,IEnumerable<SavedMap> selectedMaps,string mapList)
    {
        string list=Name(mapList);var modes=selectedModes.Select(Name).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();var maps=selectedMaps.ToArray();
        if(modes.Length==0&&maps.Length==0)throw new InvalidOperationException("Select at least one gamemode or map.");
        if(maps.Length==0&&!MapLists.ContainsKey(list))throw new InvalidOperationException("Choose an existing map list, or select maps for a new list.");
        if(modes.Length==0&&!Assignments.Values.Any(links=>links.Contains(list)))throw new InvalidOperationException("Select gamemodes for this map list, or choose an existing linked list.");
        if(maps.Length>0)
        {
            var entries=new List<string>();
            foreach(var map in maps.DistinctBy(m=>m.Id,StringComparer.OrdinalIgnoreCase))
            {
                if(!ValidMapId(map.Id))throw new InvalidDataException("Invalid installed map identity.");
                string name=Name(map.Name);
                string? entry=MapReferences.FirstOrDefault(p=>p.Value.FileId.Equals(map.Id,StringComparison.OrdinalIgnoreCase)).Key;
                if(entry==null)
                {
                    entry=MapLists.Values.SelectMany(v=>v).FirstOrDefault(n=>n.Equals(name,StringComparison.OrdinalIgnoreCase))??name;int suffix=0;
                    var used=MapLists.Values.SelectMany(v=>v).Concat(MapReferences.Keys).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    if(!MapReferences.Keys.Contains(entry,StringComparer.OrdinalIgnoreCase))used.Remove(entry);
                    while(used.Contains(entry)) {string tail=++suffix==1?" (custom)":" (custom "+suffix+")";entry=name[..Math.Min(name.Length,120-tail.Length)]+tail;}
                    MapReferences[entry]=new(name,map.Id);
                }
                entries.Add(entry);
            }
            MapLists[list]=MapLists.GetValueOrDefault(list,[]).Concat(entries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
        foreach(string mode in modes)
        {
            string entry=Gamemodes.FirstOrDefault(m=>m.Equals(mode,StringComparison.OrdinalIgnoreCase))??mode;
            if(!Gamemodes.Contains(entry))Gamemodes.Add(entry);
            Assignments[entry]=Assignments.GetValueOrDefault(entry,[]).Append(list).Distinct(StringComparer.Ordinal).ToList();
        }
        Validate();
    }
    public HostingMapReference MapSelection(string name,IEnumerable<SavedMap> installedMaps)
    {
        var pinned=MapReferences.SingleOrDefault(p=>p.Key.Equals(name,StringComparison.OrdinalIgnoreCase)).Value;
        if (pinned is {FileId.Length: 0}) return pinned;
        var matches=installedMaps.Where(m=>pinned!=null?m.Id.Equals(pinned.FileId,StringComparison.OrdinalIgnoreCase):m.Name.Equals(name,StringComparison.OrdinalIgnoreCase)).ToArray();
        if(matches.Length>1)throw new InvalidOperationException("More than one installed map matches this rotation entry. Choose it in Edit rotation to save its exact identity.");
        if(pinned!=null&&matches.Length==0)throw new InvalidOperationException("The installed custom map is missing: "+name+". Reinstall it or choose a different rotation entry.");
        return new(matches.SingleOrDefault()?.Name??name,matches.SingleOrDefault()?.Id??"");
    }
    public string[] MapsFor(string mode) => Assignments.GetValueOrDefault(mode, []).SelectMany(list => MapLists.GetValueOrDefault(list, [])).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    static readonly Dictionary<string,string> NativeNames=new(StringComparer.OrdinalIgnoreCase)
    {
        ["Team Deathmatch"]="Team Deathmatch (1 Round)",
        ["Domination"]="Domination (1 Round)",
        ["Takedown"]="Takedown (OG)",
        ["Classic Takedown"]="Takedown Classic",
        ["Shotty Snipers Team"]="Team Shotty Snipers (Aeros)",
        ["SWAT"]="Team SWAT (Aeros)",
        ["FFA OITC"]="FFA One in the Chamber (Goliath)",
        ["FFA One in the Chamber"]="FFA One in the Chamber (Goliath)"
    };
    public static string CopyModeName(string mode) => NativeNames.GetValueOrDefault(mode,mode);
    public static string NativeModeSelector(string mode,IEnumerable<string> installedNames)
    {
        if(installedNames.Contains(mode,StringComparer.OrdinalIgnoreCase))return mode;
        string name=CopyModeName(mode);
        return BaseModes.All.SingleOrDefault(b=>b.Name.Equals(name,StringComparison.OrdinalIgnoreCase))?.Variant??mode;
    }
    public static IReadOnlyList<BaseMode> FactionModes(string mode)
    {
        string[] ids=mode.Equals("SWAT",StringComparison.OrdinalIgnoreCase) || mode.Equals("Team SWAT",StringComparison.OrdinalIgnoreCase)
            ? ["swat","team-swat-meridian","team-swat-sabrask"]
            : mode.Equals("Shotty Snipers Team",StringComparison.OrdinalIgnoreCase) || mode.Equals("Team Shotty Snipers",StringComparison.OrdinalIgnoreCase)
                ? ["team-shotty-snipers-aeros","team-shotty-snipers-meridian","team-shotty-snipers-sabrask"] : [];
        return Array.AsReadOnly(ids.Select(BaseModes.Find).ToArray());
    }
}

public sealed record HostingSpin(string Gamemode, string Map)
{
    public BaseMode? Submode {get;init;}
    public HostingModeReference? Reference { get; init; }
    public string SelectionName => Submode?.Name ?? Reference?.Name ?? Gamemode;
    public string ModeSelector(IEnumerable<string> installedNames)
    {
        if (Submode != null) return Submode.Variant;
        if (Reference == null) return HostingRotation.NativeModeSelector(Gamemode, installedNames);
        if (Reference.Source == "Custom" && installedNames.Count(n => n.Equals(Reference.Name, StringComparison.OrdinalIgnoreCase)) != 1)
            throw new InvalidOperationException($"Custom mode {Reference.Name} is missing or ambiguous. Check Gamemodes.");
        return Reference.Selector;
    }
}
public sealed class HostingSpinner(Func<int, int>? choose = null)
{
    readonly Queue<string> recentModes = [];
    readonly Dictionary<string, int> mapTurns = new(StringComparer.OrdinalIgnoreCase);
    int turn;
    int Pick(int count)
    {
        int index = (choose ?? RandomNumberGenerator.GetInt32)(count);
        return index >= 0 && index < count ? index : throw new InvalidOperationException("Invalid random selection.");
    }
    public void Reset() { recentModes.Clear(); mapTurns.Clear(); turn = 0; }
    public HostingSpin Spin(HostingRotation rotation,IEnumerable<string>? installedNames=null)
    {
        rotation.Validate();
        string[] modes = rotation.Gamemodes.Where(m => rotation.MapsFor(m).Length > 0).ToArray();
        if (modes.Length == 0) throw new InvalidOperationException("Link a gamemode to at least one map list before spinning.");
        string[] eligibleModes = modes.Where(m => !recentModes.Contains(m)).ToArray();
        if (eligibleModes.Length == 0) { recentModes.Clear(); eligibleModes = modes; }
        string mode = eligibleModes[Pick(eligibleModes.Length)];
        int modeLimit = (int)Math.Ceiling((modes.Length - 1) / 2d);
        recentModes.Enqueue(mode); while (recentModes.Count > modeLimit) recentModes.Dequeue();
        string[] maps = rotation.MapsFor(mode);
        int cooldown = (int)Math.Ceiling((maps.Length - 1) / 2d);
        turn++;
        string[] eligibleMaps = maps.Where(m => !mapTurns.TryGetValue(m, out int last) || turn - last > cooldown).ToArray();
        // Differently sized overlapping pools can temporarily exhaust their cooldown.
        if (eligibleMaps.Length == 0)
        {
            int oldest = maps.Min(m => mapTurns.GetValueOrDefault(m, int.MinValue));
            eligibleMaps = maps.Where(m => mapTurns.GetValueOrDefault(m, int.MinValue) == oldest).ToArray();
        }
        string map = eligibleMaps[Pick(eligibleMaps.Length)]; mapTurns[map] = turn;
        // Draw the family once, then a faction. History and map assignments
        // continue to use the parent, so three children do not add weight.
        var reference = rotation.ModeReferences.GetValueOrDefault(mode);
        IReadOnlyList<BaseMode> submodes = reference?.Source switch
        {
            "Group" => HostingRotation.FactionModes(reference.Name),
            null when !(installedNames ?? []).Contains(mode, StringComparer.OrdinalIgnoreCase) => HostingRotation.FactionModes(mode),
            _ => []
        };
        return new(mode,map){Reference=reference,Submode=submodes.Count>0?submodes[Pick(submodes.Count)]:null};
    }
}
