using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
namespace SGL.Core;

/// <summary>Incremental log facts only. Display names are observations, not accounts.</summary>
public sealed class StatisticsLog
{
    static readonly Regex Stamp = new(@"^\[(\d{4}\.\d{2}\.\d{2}-\d{2}\.\d{2}\.\d{2}:\d{3,6})\]\[\s*(\d+)\]", RegexOptions.CultureInvariant);
    static readonly Regex Experience = new(@"^Starting experience load \((SERVER|CLIENT)\): Default__EXP_([a-zA-Z0-9_]{1,96})_C$", RegexOptions.CultureInvariant);
    static readonly Dictionary<string, string> Modes = new() { ["KOTH"] = "koth", ["Domination"] = "domination", ["Takedown"] = "takedown", ["Hangman"] = "arena_royale", ["MultiteamHotzone"] = "multiteam_hotzone", ["Firecracker"] = "firecracker", ["GunGame"] = "gungame", ["Hotzone"] = "hotzone", ["TeabagConfirmed"] = "teabag_confirmed", ["Splitball"] = "splitball" };
    public JsonObject State
    {
        get;
    }
    readonly string collector, generation;
    public StatisticsLog(string collector, string generation, JsonObject? state = null)
    {
        this.collector = collector;
        this.generation = generation;
        State = state ?? new JsonObject { ["authority"] = "unknown", ["authorityLost"] = false, ["names"] = new JsonArray(), ["lineNumber"] = 0L };
    }
    public static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    JsonObject? Match => State["match"] as JsonObject;
    void AddName(string name)
    {
        if (name.Length is < 1 or > 128 || name.Any(char.IsControl))
            return;
        var names = State["names"]!.AsArray();
        if (!names.Any(n => (string?)n == name) && names.Count < 64)
            names.Add(name);
    }
    void CloseRound()
    {
        if (State["outcome"] is not JsonObject outcome || Match is not JsonObject match)
            return;
        State["outcome"] = null;
        if (outcome["outcome"] != null)
        {
            match["rounds"]!.AsArray().Add(outcome.DeepClone());
            match["roundOpen"] = false;
        }
    }
    static bool TimedTeamTie(JsonNode? outcome)
    {
        if ((string?)outcome?["outcome"] != "Experience.Outcome.Tie.AllParticipants"
            || (string?)outcome["reason"] != "Experience.OutcomeReason.Timeout.Normal"
            || outcome["scores"] is not JsonArray scores || outcome["winners"] is not JsonArray winners)
            return false;
        var teams = scores.Where(s => (string?)s?["kind"] == "team").ToArray();
        if (teams.Length is < 2 or > 32 || winners.Count != teams.Length)
            return false;
        var labels = teams.Select(s => (string)s!["label"]!).ToHashSet(StringComparer.Ordinal);
        return labels.Count == teams.Length && labels.All(label => Regex.IsMatch(label, @"\ATeam_(?:[0-9]|[12][0-9]|3[01])\z"))
            && winners.Select(w => (string?)w).Distinct(StringComparer.Ordinal).Count() == winners.Count
            && winners.All(w => labels.Contains((string?)w ?? ""))
            && teams.All(s => (double)s!["value"]! == (double)teams[0]!["value"]!);
    }
    JsonObject? Finish(string reason)
    {
        CloseRound();
        if (Match is not JsonObject match)
            return null;
        State["match"] = null;
        var connections = State["connections"] as JsonObject;
        State.Remove("connections");
        var rounds = match["rounds"]!.AsArray();
        bool arena = match["experiences"]?.AsArray().Any(e => (string?)e == "Hangman") == true
            && match["modes"]!.AsArray().All(m => (string?)m == "arena_royale");
        bool valid = rounds.Count > 0 && !(bool)match["roundOpen"]! && rounds.All(r =>
            TimedTeamTie(r) || (arena && r!["scores"]!.AsArray().Count == 0
                ? (string?)r["outcome"] == "Experience.Outcome.Winner" && (string?)r["reason"] == "Experience.OutcomeReason.Takedown.TeamWipe"
                    && r["winners"]!.AsArray().Count > 0 && r["winners"]!.AsArray().All(w => Regex.IsMatch((string?)w ?? "", @"\ATeam_[0-9]{1,2}\z"))
                : (string?)r!["outcome"] is "Experience.Outcome.Winner" or "Experience.Outcome.Draw" && r["scores"]!.AsArray().Count > 0 && ((string?)r["outcome"] == "Experience.Outcome.Draw" || r["winners"]!.AsArray().Count > 0 && r["winners"]!.AsArray().All(w => r["scores"]!.AsArray().Any(s => (string?)s!["label"] == (string?)w)))));
        bool complete = reason == "postgame" && valid && (string?)match["sourceRole"] == "server" && !(bool)State["authorityLost"]!;
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var r in rounds)
        {
            var local = r!["scores"]!.AsArray().Where(s => (string?)s!["kind"] == "player").GroupBy(s => (string)s!["label"]!);
            foreach (var group in local)
                counts[group.Key] = Math.Max(counts.GetValueOrDefault(group.Key), group.Count());
        }
        foreach (var name in State["names"]!.AsArray().Select(n => (string)n!).Concat(match["medals"]!.AsArray().Select(m => (string)m!["displayName"]!)))
            counts.TryAdd(name, 1);
        var participants = new JsonArray();
        var refs = new Dictionary<string, string?>();
        foreach (var pair in counts.OrderBy(p => p.Key, StringComparer.Ordinal).Take(64))
        {
            for (int i = 0; i < pair.Value; i++)
            {
                string id = "p" + Hash(pair.Key + ":" + i)[..24];
                participants.Add(new JsonObject { ["id"] = id, ["displayName"] = pair.Key, ["isBot"] = null });
                refs[pair.Key] = pair.Value == 1 ? id : null;
            }
        }
        State["names"] = new JsonArray();
        var medals = match["medals"]!.AsArray();
        foreach (var medal in medals)
            medal!["participantId"] = refs.GetValueOrDefault((string)medal["displayName"]!);
        var key = new JsonObject { ["collectorId"] = collector, ["sourceGenerationId"] = generation, ["matchStartOffset"] = (long)match["startOffset"]! };
        var modes = match["modes"]!.AsArray().Select(n => (string)n!).ToHashSet(StringComparer.Ordinal);
        var experiences = match["experiences"] as JsonArray ?? new JsonArray();
        bool takedown = rounds.Any(r => ((string?)r!["reason"])?.StartsWith("Experience.OutcomeReason.Takedown.", StringComparison.Ordinal) == true)
            || medals.Any(m => (string?)m!["code"] == "MD_Takedown_TeamWipe");
        if (takedown && !experiences.Any(e => (string?)e == "Hangman")) modes.Add("takedown");
        if (modes.Count == 0 && experiences.Any(e => (string?)e == "Deathmatch")) modes.Add("deathmatch");
        var observation = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["observationId"] = Hash(collector + ":" + generation + ":" + (long)match["startOffset"]! + ":log:1"),
            ["matchKey"] = key,
            ["source"] = "game_log",
            ["sourceRevision"] = 1,
            ["startedAt"] = null,
            ["endedAt"] = null,
            ["clockStatus"] = "unverified",
            ["sourceTimestampRaw"] = (string?)State["lastStamp"] ?? "unknown",
            ["completion"] = complete ? "complete" : "incomplete",
            ["sourceRole"] = (string?)match["sourceRole"] ?? "unknown",
            ["mode"] = new JsonObject { ["family"] = modes.Count == 1 ? modes.Single() : "unknown", ["rulesScope"] = "unknown" },
            ["modeEvidence"] = experiences.DeepClone(),
            ["map"] = (string?)match["map"],
            ["participants"] = participants,
            ["rounds"] = rounds.DeepClone(),
            ["medals"] = medals.DeepClone(),
            ["finishReason"] = reason,
            ["authorityLost"] = (bool)State["authorityLost"]!
        };
        StatisticsParticipation.Attach(observation, match, connections);
        return observation;
    }
    public List<JsonObject> Interrupt(string reason = "stream_changed")
    {
        State["scoreboardBoundary"] = null;
        var result = Finish(reason);
        State["authorityLost"] = true;
        State.Remove("connections");
        State["authority"] = "unknown";
        State["names"] = new JsonArray();
        return result is null ? [] : [result];
    }
    public List<JsonObject> Line(string line, long startOffset)
    {
        if (Encoding.UTF8.GetByteCount(line) > 65536)
            throw new InvalidDataException("Statistics log line exceeds its size limit.");
        State["lineNumber"] = (long)State["lineNumber"]! + 1;
        var stamp = Stamp.Match(line);
        if (State["outcome"] != null && (stamp.Success || string.IsNullOrWhiteSpace(line)))
            CloseRound();
        if (State["outcome"] is JsonObject outcome)
        {
            if (line.StartsWith("Tag: ", StringComparison.Ordinal))
                outcome["outcome"] = line[5..].Trim();
            else if (line.StartsWith("Reason:", StringComparison.Ordinal))
                outcome["reason"] = line[7..].Trim();
            else if (line is "Winners:" or "Scores:")
                State["section"] = line[..^1];
            else if ((string?)State["section"] == "Winners" && line.TrimStart().StartsWith("- ", StringComparison.Ordinal))
                outcome["winners"]!.AsArray().Add(line.Trim()[2..]);
            else if ((string?)State["section"] == "Scores")
            {
                var score = Regex.Match(line, @"^(.*?) = (-?\d+(?:\.\d+)?)$");
                if (score.Success && double.TryParse(score.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value))
                    outcome["scores"]!.AsArray().Add(new JsonObject { ["label"] = score.Groups[1].Value, ["kind"] = Regex.IsMatch(score.Groups[1].Value, @"^Team_\d+$") ? "team" : "player", ["value"] = value });
            }
            if (outcome["scores"]!.AsArray().Count > 128 || outcome["winners"]!.AsArray().Count > 64)
                throw new InvalidDataException("Statistics outcome exceeds its roster limit.");
            return [];
        }
        if (!stamp.Success)
            return [];
        State["lastStamp"] = stamp.Groups[1].Value;
        string rest = line[stamp.Length..];
        int colon = rest.IndexOf(": ", StringComparison.Ordinal);
        if (colon < 0)
            return [];
        string category = rest[..colon], message = rest[(colon + 2)..];
        var results = new List<JsonObject>();
        if (category == "LogLoad" && message.StartsWith("LoadMap: ", StringComparison.Ordinal))
        {
            State["scoreboardBoundary"] = null;
            if (Finish("map_changed") is JsonObject ended)
                results.Add(ended);
            State.Remove("connections");
            State["map"] = message[9..].Split('?')[0];
            State["names"] = new JsonArray();
        }
        if (category == "LogNet")
        {
            StatisticsParticipation.Network(State, message, stamp.Groups[1].Value, stamp.Groups[2].Value);
            if (message.StartsWith("Join succeeded: ", StringComparison.Ordinal)) AddName(message[16..].Trim());
        }
        var exp = category == "LogGF1047Experience" ? Experience.Match(message) : System.Text.RegularExpressions.Match.Empty;
        if (exp.Success)
        {
            string role = exp.Groups[1].Value.ToLowerInvariant(), experience = exp.Groups[2].Value;
            if (experience != "PostGame_Generic" || role != "server") State["scoreboardBoundary"] = null;
            if ((string?)State["authority"] == "server" && role == "client")
                State["authorityLost"] = true;
            State["authority"] = role;
            if (experience is "PostGame_Generic" or "PreGame_Generic" or "PreGame_Hangman")
            {
                string? startedStamp = (string?)Match?["startedStamp"];
                if (Finish(experience == "PostGame_Generic" ? "postgame" : "pregame") is JsonObject ended)
                {
                    results.Add(ended);
                    if (experience == "PostGame_Generic" && role == "server" && (string?)ended["completion"] == "complete")
                        State["scoreboardBoundary"] = new JsonObject { ["observationId"] = (string)ended["observationId"]!, ["endOffset"] = startOffset,
                            ["startedAtRaw"] = startedStamp, ["endedAtRaw"] = (string?)State["lastStamp"] };
                }
            }
            else if (experience != "Intermission_Generic")
            {
                if (Match is null)
                    State["match"] = new JsonObject { ["startOffset"] = startOffset, ["startedStamp"] = (string?)State["lastStamp"], ["sourceRole"] = role, ["map"] = (string?)State["map"], ["rounds"] = new JsonArray(), ["medals"] = new JsonArray(), ["modes"] = new JsonArray() };
                var evidence = Match!["experiences"] as JsonArray;
                if (evidence is null) Match["experiences"] = evidence = new JsonArray();
                if (!evidence.Any(n => (string?)n == experience))
                {
                    if (evidence.Count >= 64) throw new InvalidDataException("Statistics experience limit exceeded.");
                    evidence.Add(experience);
                }
                Match!["roundOpen"] = true;
                if (Modes.TryGetValue(experience, out string? mode) && !Match["modes"]!.AsArray().Any(n => (string?)n == mode))
                    Match["modes"]!.AsArray().Add(mode);
            }
        }
        if (Match is JsonObject active)
        {
            if (category == "LogGF1047Experience" && message == "SetExperienceOutcome called:")
            {
                if (active["rounds"]!.AsArray().Count >= 100)
                    throw new InvalidDataException("Statistics round limit exceeded.");
                StatisticsParticipation.MarkOutcome(State, active, stamp.Groups[1].Value);
                State["outcome"] = new JsonObject { ["ordinal"] = active["rounds"]!.AsArray().Count + 1, ["winners"] = new JsonArray(), ["scores"] = new JsonArray() };
                State["section"] = null;
            }
            else if (category == "LogGF1047Medal" && Regex.Match(message, @"^Awarding (\S+) to (.+)$") is { Success: true } medal)
            {
                if (active["medals"]!.AsArray().Count >= 20000)
                    throw new InvalidDataException("Statistics medal limit exceeded.");
                active["medals"]!.AsArray().Add(new JsonObject { ["position"] = startOffset, ["code"] = medal.Groups[1].Value, ["displayName"] = medal.Groups[2].Value });
            }
        }
        if (category == "LogExit" && message is "Preparing to exit" or "Preparing to exit." or "Exiting.")
            results.AddRange(Interrupt("process_exit"));
        return results;
    }
}
