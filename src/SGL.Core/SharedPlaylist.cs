using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace SGL.Core;

// A portable copy of one playlist. Do not serialize host settings, the save
// manifest, recent draws, credentials or unrelated local playlists.
public sealed record SharedPlaylist(int Version, string Name, HostingRotation Playlist)
{
    public const int MaxBytes = 512 * 1024;
    static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 12
    };

    public static SharedPlaylist Create(string title, HostingRotation source, GameSnapshot installed)
    {
        source.Validate();
        // Resolve legacy unpinned labels against the sender's catalog once.
        // Preserve source order and draw weights, including grouped factions.
        var copy = source.Copy();
        var editor = new HostingRotationEditor(copy, installed);
        var canonical = editor.Build();
        copy.ModeReferences = canonical.ModeReferences;
        copy.MapReferences = canonical.MapReferences;
        return Read(JsonSerializer.SerializeToUtf8Bytes(new SharedPlaylist(1, title, copy), Options));
    }

    public byte[] Bytes() => JsonSerializer.SerializeToUtf8Bytes(this, Options);
    public static SharedPlaylist Read(byte[] data)
    {
        if (data.Length is 0 or > MaxBytes) throw new InvalidDataException("Choose a playlist up to 512 KB.");
        try
        {
            var item = JsonSerializer.Deserialize<SharedPlaylist>(data, Options);
            if (item is not { Version: 1, Name: not null, Playlist: not null } || HostingRotation.Name(item.Name) != item.Name)
                throw new InvalidDataException("Invalid playlist or unsupported version.");
            var p = item.Playlist;
            p.Validate();
            if (!p.Assignments.Values.Any(pools => pools.Count != 0) ||
                p.Gamemodes.Any(k => k.StartsWith("PortalWarsGameVariant:", StringComparison.OrdinalIgnoreCase)) ||
                p.ModeReferences.Keys.Except(p.Gamemodes).Any() ||
                p.MapReferences.Keys.Except(p.MapLists.Values.SelectMany(x => x), StringComparer.OrdinalIgnoreCase).Any())
                throw new InvalidDataException("Check the links between gamemodes and map lists.");
            return item;
        }
        catch (Exception e) when (e is JsonException or NullReferenceException or ArgumentException or InvalidOperationException)
        { throw new InvalidDataException("The playlist definition is invalid.", e); }
    }

    public string UniqueName(IEnumerable<string> names)
    {
        var taken = names.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!taken.Contains(Name)) return Name;
        for (int n=2;;n++)
        {
            string suffix = $" ({n})";
            var candidate = Name[..Math.Min(120-suffix.Length, Name.Length)].TrimEnd() + suffix;
            if (!taken.Contains(candidate)) return candidate;
        }
    }

    public string Review(GameSnapshot installed)
    {
        var editor = new HostingRotationEditor(Playlist, installed);
        var missing = editor.Gamemodes.Concat(editor.Maps)
            .Where(c => c.Pools.Count != 0 && (c.Source == "Other" || c.Ambiguous))
            .Select(c => c.Name).Distinct().ToArray();
        var lines = new List<string>();
        if (missing.Length > 0) lines.Add("Missing or ambiguous on this PC · " + string.Join(", ", missing));
        foreach (var (list, maps) in Playlist.MapLists)
        {
            var modes = Playlist.Gamemodes.Where(m => Playlist.Assignments.GetValueOrDefault(m, []).Contains(list));
            lines.Add($"{list}   /   {maps.Count} maps\n{string.Join(", ", modes)}\n{string.Join(", ", maps)}");
        }
        return string.Join("\n\n", lines);
    }

    public JsonObject Publication(bool isPublic, LibraryItem? existing = null)
    {
        var body = new JsonObject {
            ["requestId"] = Guid.NewGuid().ToString("N"), ["kind"] = "playlist",
            ["title"] = Name, ["visibility"] = isPublic ? "public" : "private",
            ["description"] = $"{Playlist.Gamemodes.Count(m => Playlist.MapsFor(m).Length > 0)} modes · " +
                $"{Playlist.MapLists.Values.SelectMany(m => m).Distinct(StringComparer.OrdinalIgnoreCase).Count()} maps · {Playlist.MapLists.Count} lists",
            ["content"] = JsonNode.Parse(Bytes())
        };
        if (existing != null)
        {
            body["expectedRevisionId"] = existing.LatestRevisionId;
            body["changeNote"] = "Updated playlist";
        }
        return body;
    }
}
