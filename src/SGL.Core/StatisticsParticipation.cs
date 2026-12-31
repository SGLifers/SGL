using System.Globalization;
using System.Text.Json.Nodes;

namespace SGL.Core;

// Only inspect lifecycle messages already read by the stats journal. Nothing here
// polls the game. The journal stores opaque, map-local keys, never login lines.
internal static class StatisticsParticipation
{
    const long Day = 86_400_000;
    static long? Millis(string? stamp) =>
        DateTime.TryParseExact(stamp, "yyyy.MM.dd-HH.mm.ss:FFFFFF", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var value) ? value.Ticks / TimeSpan.TicksPerMillisecond : null;

    static string? RequestKey(string message)
    {
        int start = message.IndexOf("?Name=", StringComparison.Ordinal);
        if (start < 0) return null;
        start += 6;
        int end = message.IndexOf('?', start);
        return end > start && end - start <= 256 ? StatisticsLog.Hash(message[start..end]) : null;
    }

    static string? Connection(JsonObject state, string message, string prefix)
    {
        int start = message.LastIndexOf(prefix, StringComparison.Ordinal);
        if (start < 0) return null;
        start += prefix.Length;
        int end = message.IndexOf(' ', start);
        return end > start && end - start <= 10 && message[start..end].All(char.IsAsciiDigit)
            ? StatisticsLog.Hash((string)state["salt"]! + message[start..end])[..24] : null;
    }

    public static void Network(JsonObject parser, string message, string stamp, string frame)
    {
        bool login = message.StartsWith("Login request: ", StringComparison.Ordinal);
        bool request = message.StartsWith("Join request: ", StringComparison.Ordinal);
        bool joined = message.StartsWith("Join succeeded: ", StringComparison.Ordinal);
        bool closed = message.StartsWith("UNetConnection::Close:", StringComparison.Ordinal) ||
                      message.StartsWith("UNetDriver::RemoveClientConnection ", StringComparison.Ordinal);
        if (!(login || request || joined || closed)) return;
        var state = (parser["connections"] ??= new JsonObject {
            ["salt"] = Guid.NewGuid().ToString("N"), ["pending"] = new JsonObject(),
            ["active"] = new JsonObject(), ["events"] = new JsonArray()
        }).AsObject();
        var pending = state["pending"]!.AsObject();
        var active = state["active"]!.AsObject();
        var events = state["events"]!.AsArray();
        if (login)
        {
            if (RequestKey(message) is string key && pending.Count < 64)
                pending[key] = pending.ContainsKey(key) ? null : Connection(state, message, " userId: Epic:");
            return;
        }
        if (request)
        {
            state["joining"] = null;
            if (RequestKey(message) is string key && pending.ContainsKey(key))
            {
                state["joining"] = (string?)pending[key];
                state["frame"] = frame;
                pending.Remove(key);
            }
            return;
        }

        string name;
        string? connection;
        if (joined)
        {
            name = message[16..].Trim();
            connection = frame == (string?)state["frame"] ? (string?)state["joining"] : null;
            state["joining"] = null;
            if (name.Length is < 1 or > 128 || name.Any(char.IsControl)) return;
            if (connection != null && active.Count < 64)
            {
                if (active.ContainsKey(connection)) state["uncertain"] = true;
                active[connection] = name;
            }
            else connection = null;
        }
        else
        {
            if (!message.Contains("IsServer: YES", StringComparison.Ordinal)) return;
            connection = Connection(state, message, " UniqueId: Epic:");
            if (connection == null)
            {
                if (!message.Contains("PC: NULL", StringComparison.Ordinal)) state["uncertain"] = true;
                return;
            }
            // Close and RemoveClientConnection often describe the same departure.
            if ((string?)active[connection] is not string departed) return;
            name = departed;
            active.Remove(connection);
        }
        if (events.Count == 256 || Millis(stamp) is not long time)
        {
            state["uncertain"] = true;
            return;
        }
        events.Add(new JsonObject { ["name"] = name, ["key"] = connection, ["join"] = joined, ["time"] = time });
    }

    public static void MarkOutcome(JsonObject parser, JsonObject match, string stamp)
    {
        // Overwrite at every round. Intermissions belong to the match; the
        // interval between the final result and postgame does not.
        match["resultStamp"] = stamp;
        match["eventCount"] = parser["connections"]?["events"]?.AsArray().Count ?? 0;
    }

    public static void Attach(JsonObject observation, JsonObject match, JsonObject? state)
    {
        if ((string?)observation["completion"] != "complete" ||
            Millis((string?)match["startedStamp"]) is not long start ||
            Millis((string?)match["resultStamp"]) is not long end || end - start is < 0 or > Day) return;
        var events = (state?["events"]?.AsArray() ?? []).Take((int?)match["eventCount"] ?? 0)
            .OfType<JsonObject>().ToLookup(e => (string)e["name"]!, StringComparer.Ordinal);
        var players = observation["participants"]!.AsArray().OfType<JsonObject>().ToArray();
        observation["playDurationMs"] = end - start;
        foreach (var group in players.GroupBy(p => (string)p["displayName"]!, StringComparer.Ordinal))
        {
            if (group.Count() != 1) continue;
            var history = events[group.Key].ToArray();
            if (history.Length is < 1 or > 32) continue;
            string? key = (string?)history[0]["key"];
            bool reliable = key != null && (bool?)state?["uncertain"] != true;
            bool connected = false;
            long last = -Day;
            var timeline = new JsonArray();
            foreach (var e in history)
            {
                long offset = (long)e["time"]! - start;
                if (offset < last || offset > end - start) { timeline.Clear(); break; }
                last = offset;
                bool join = (bool)e["join"]!;
                reliable &= key == (string?)e["key"] && connected != join;
                connected = join;
                if (!join && offset < 0) { timeline.Clear(); continue; }
                timeline.Add(new JsonObject { ["type"] = join ? "join" : "leave", ["offsetMs"] = offset });
            }
            if (timeline.Count == 0) continue;
            bool late = (long)timeline[0]!["offsetMs"]! > 0;
            bool? entire = !reliable ? null : !late && timeline.Count == 1 && connected;
            group.Single()["participation"] = new JsonObject { ["events"] = timeline, ["presentEntireMatch"] = entire };
        }
        // Participation is optional. Preserve the original observation even
        // if a very busy match was already close to the transport limit.
        if (System.Text.Encoding.UTF8.GetByteCount(observation.ToJsonString()) > 256 * 1024)
        {
            observation.Remove("playDurationMs");
            foreach (var player in players) player.Remove("participation");
        }
    }
}
