using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
namespace SGL.Core;

public static class SharedPackages
{
    public const int MaximumMaps = 20;
    const int MaximumManifest = 512_000;
    static bool MapPack(SharedPackage package) => package.Entries.Count >= 2 && package.Entries.All(e => e.Kind == "map");

    public static void Validate(SharedPackage package)
    {
        var entries = package.Entries;
        if (entries.Count is < 1 or > MaximumMaps || entries.Select(e => e.ItemId).Distinct().Count() != entries.Count)
            throw new InvalidDataException("Choose up to 20 distinct items.");
        if (MapPack(package))
        {
            if (entries.Sum(e => e.Data.LongLength) > Maps.MaximumArchive)
                throw new InvalidDataException("Map packs are limited to 128 MB in total.");
        }
        else if (entries.Count > 2 || entries.Select(e => e.Kind).Distinct().Count() != entries.Count)
            throw new InvalidDataException("Choose a map, a gamemode, one of each, or a map pack.");
        foreach (var item in package.Entries)
        {
            _ = SharedTags.Read(item.Attribution);
            if (!LibraryClient.ValidId(item.ItemId) || !LibraryClient.ValidId(item.RevisionId) || item.Kind is not ("map" or "mode"))
                throw new InvalidDataException("Invalid shared package identity.");
            if (item.Kind == "map")
                Maps.Inspect(item.Data);
            else
            {
                if (item.Data.Length > 1_048_576)
                    throw new InvalidDataException("Mode exceeds 1 MB.");
                Modes.Validate(Configuration.Wrapped(Json.Read(Encoding.UTF8.GetString(item.Data)).AsObject()));
            }
        }
    }
    public static byte[] Pack(SharedPackage package)
    {
        Validate(package);
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            var entries = new JsonArray();
            foreach (var item in package.Entries)
            {
                if (!LibraryClient.ValidId(item.ItemId) || !LibraryClient.ValidId(item.RevisionId) || item.Kind is not ("map" or "mode"))
                    throw new InvalidDataException("Invalid shared package identity.");
                string path = item.Kind + "/" + item.ItemId + (item.Kind == "map" ? ".bin" : ".json");
                using (var content = zip.CreateEntry(path, CompressionLevel.Fastest).Open())
                    content.Write(item.Data);
                entries.Add(new JsonObject { ["itemId"] = item.ItemId, ["revisionId"] = item.RevisionId, ["kind"] = item.Kind, ["title"] = item.Title, ["path"] = path, ["size"] = item.Data.Length, ["sha256"] = Json.Hash(item.Data), ["attribution"] = item.Attribution.DeepClone() });
            }
            string manifest = new JsonObject { ["format"] = "sgl-package", ["version"] = MapPack(package) ? 2 : 1, ["title"] = package.Title, ["bundleId"] = package.BundleId, ["bundleRevisionId"] = package.BundleRevisionId, ["entries"] = entries }.ToJsonString();
            if (Encoding.UTF8.GetByteCount(manifest) > MaximumManifest)
                throw new InvalidDataException("Package metadata exceeds 512 KB.");
            using var writer = new StreamWriter(zip.CreateEntry("manifest.json").Open(), new UTF8Encoding(false));
            writer.Write(manifest);
        }
        return output.ToArray();
    }
    public static SharedPackage Read(byte[] data)
    {
        if (data.Length > 130_000_000)
            throw new InvalidDataException("Shared package exceeds 130 MB.");
        using var stream = new MemoryStream(data, false);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        if (zip.Entries.Count is < 2 or > MaximumMaps + 1 || zip.Entries.Sum(e => e.Length) > 130_000_000 || zip.Entries.Select(e => e.FullName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != zip.Entries.Count)
            throw new InvalidDataException("Invalid package entries or expansion size.");
        var metadata = zip.GetEntry("manifest.json") ?? throw new InvalidDataException("Missing package manifest.");
        if (metadata.Length > MaximumManifest)
            throw new InvalidDataException("Package manifest exceeds 512 KB.");
        JsonObject manifest;
        using (var reader = new StreamReader(metadata.Open()))
            manifest = Json.Read(reader.ReadToEnd()).AsObject();
        if ((string?)manifest["format"] != "sgl-package" || (int?)manifest["version"] is not (1 or 2))
            throw new InvalidDataException("Unsupported shared package version.");
        var entries = new List<SharedEntry>();
        var nodes = manifest["entries"]!.AsArray();
        if (nodes.Count + 1 != zip.Entries.Count)
            throw new InvalidDataException("File count does not match the manifest.");
        var seen = new HashSet<string>();
        foreach (var node in nodes)
        {
            string id = (string)node!["itemId"]!, revision = (string)node["revisionId"]!, kind = (string)node["kind"]!;
            string expectedPath = kind + "/" + id + (kind == "map" ? ".bin" : ".json");
            if (!LibraryClient.ValidId(id) || !seen.Add(id) || !LibraryClient.ValidId(revision) || kind is not ("map" or "mode") || (string?)node["path"] != expectedPath)
                throw new InvalidDataException("Invalid package file identity or path.");
            var entry = zip.GetEntry(expectedPath) ?? throw new InvalidDataException("Missing package file.");
            if (entry.Length != (long)node["size"]! || entry.Length > (kind == "map" ? Maps.MaximumArchive : 1_048_576))
                throw new InvalidDataException("Invalid package file size.");
            using var content = entry.Open();
            using var bytes = new MemoryStream();
            content.CopyTo(bytes);
            var value = bytes.ToArray();
            if (!Json.Hash(value).Equals((string?)node["sha256"], StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Package checksum did not match.");
            if (kind == "map")
                Maps.Inspect(value);
            else
                Modes.Validate(Configuration.Wrapped(Json.Read(Encoding.UTF8.GetString(value)).AsObject()));
            entries.Add(new(id, revision, kind, (string)node["title"]!, value, node["attribution"]?.AsObject() ?? new()));
        }
        var package = new SharedPackage((string)manifest["title"]!, entries, (string?)manifest["bundleId"], (string?)manifest["bundleRevisionId"]);
        if (MapPack(package) != ((int)manifest["version"]! == 2))
            throw new InvalidDataException("Package contents do not match its format version.");
        Validate(package);
        return package;
    }
}
