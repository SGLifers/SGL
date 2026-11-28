using System.Text;
using System.Text.Json.Nodes;
using SGL.Core;

// Offline, explicit operator tool. It never opens a journal or contacts a service.
if (args.Length != 3) throw new ArgumentException("Usage: SGL.Statistics.Replay <log> <original-observations.json> <corrections.json>");
using var source = new FileStream(args[0], FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
if (source.Length > 128 * 1024 * 1024) throw new InvalidDataException("Log exceeds 128 MB.");
byte[] bytes = new byte[source.Length];
source.ReadExactly(bytes);
var originals = JsonNode.Parse(File.ReadAllText(args[1]))!.AsArray();
var corrections = new JsonArray();
foreach (var group in originals.GroupBy(o => o!["matchKey"]!["collectorId"]!.GetValue<string>() + ":" + o["matchKey"]!["sourceGenerationId"]!.GetValue<string>()))
{
    var first = group.First()!;
    var parser = new StatisticsLog((string)first["matchKey"]!["collectorId"]!, (string)first["matchKey"]!["sourceGenerationId"]!);
    var parsed = new Dictionary<long, JsonObject>();
    var utf8 = new UTF8Encoding(false, true);
    int start = 0;
    for (int i = 0; i < bytes.Length; i++)
    {
        if (bytes[i] != 10) continue;
        string line = utf8.GetString(bytes, start, i - start).TrimEnd('\r');
        foreach (var observation in parser.Line(line.TrimStart('\uFEFF'), start))
            parsed.Add((long)observation["matchKey"]!["matchStartOffset"]!, observation);
        start = i + 1;
    }
    foreach (var node in group)
    {
        var original = node!.AsObject();
        long offset = (long)original["matchKey"]!["matchStartOffset"]!;
        if (!parsed.TryGetValue(offset, out var recovered)) throw new InvalidDataException($"No completed observation at offset {offset}.");
        // A matching offset alone is insufficient. Match all retained event facts,
        // source status and timestamp before restoring only metadata from this log.
        foreach (string field in new[] { "map", "sourceTimestampRaw", "completion", "sourceRole", "matchKey", "medals" })
            if (!JsonNode.DeepEquals(original[field], recovered[field])) throw new InvalidDataException($"Log mismatch at {offset}: {field}.");
        var rounds = recovered["rounds"]!.DeepClone().AsArray();
        foreach (var round in rounds) round!.AsObject().Remove("reason");
        var oldRounds = original["rounds"]!.DeepClone().AsArray();
        foreach (var round in oldRounds) round!.AsObject().Remove("reason");
        if (!JsonNode.DeepEquals(rounds, oldRounds)) throw new InvalidDataException($"Outcome mismatch at {offset}.");
        for (int i = 0; i < oldRounds.Count; i++)
            if (original["rounds"]![i]!["reason"] is JsonNode reason && !JsonNode.DeepEquals(reason, recovered["rounds"]![i]!["reason"]))
                throw new InvalidDataException($"Existing outcome reason disagrees at {offset}.");
        var correction = original.DeepClone().AsObject();
        correction["mode"] = recovered["mode"]!.DeepClone();
        correction["modeEvidence"] = recovered["modeEvidence"]!.DeepClone();
        correction["rounds"] = recovered["rounds"]!.DeepClone();
        correction["sourceRevision"] = (int)original["sourceRevision"]! + 1;
        correction["observationId"] = StatisticsLog.Hash((string)original["observationId"]! + ":mode-evidence-repair:1");
        corrections.Add(correction);
        Console.WriteLine($"Verified {offset}: {(string)correction["mode"]!["family"]!}");
    }
}
File.WriteAllText(args[2], corrections.ToJsonString());
