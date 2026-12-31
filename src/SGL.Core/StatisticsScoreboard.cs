using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SGL.Core;

public sealed record StatisticsGameSession(int ProcessId, DateTimeOffset StartedAt, string Generation, string ExecutableSha256);
public sealed record ScoreboardCaptureRequest(string Id, string ObservationId, long EndOffset, StatisticsGameSession Game, DateTimeOffset RequestedAt);

/// <summary>Nonce-correlated transport to the installed read-only UE4SS mod. No networking.</summary>
public sealed class ScoreboardFileCapture
{
    public static string DefaultDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SGL", "ScoreboardPoC");
    readonly string directory;
    readonly TimeSpan timeout;
    readonly bool nativeCounterPilot;
    public ScoreboardFileCapture(string? directory = null, TimeSpan? timeout = null, bool nativeCounterPilot = false)
    {
        this.directory = Path.GetFullPath(directory ?? DefaultDirectory);
        this.timeout = timeout ?? TimeSpan.FromSeconds(12);
        this.nativeCounterPilot = nativeCounterPilot;
    }
    internal static JsonObject Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (stream.Length > 8 * 1024 * 1024) throw new InvalidDataException("Scoreboard report exceeds 8 MB.");
        return JsonNode.Parse(stream, documentOptions: new() { MaxDepth = 48 }) as JsonObject ?? throw new InvalidDataException("Invalid scoreboard report.");
    }
    public async Task<JsonObject> CaptureAsync(ScoreboardCaptureRequest request, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        if (request.Game.ExecutableSha256.Length != 64) throw new IOException("The current game executable could not be verified for scoreboard capture.");
        string statusPath = Path.Combine(directory, "status.json");
        if (!File.Exists(statusPath)) throw new IOException("Install the local scoreboard collector in Settings, then restart Splitgate.");
        var ready = Read(statusPath);
        string? runtime = (string?)ready["runtimeSession"];
        if ((int?)ready["protocolVersion"] != 2 || runtime is null || !Regex.IsMatch(runtime, "\\A[A-Za-z0-9_-]{1,96}\\z")
            || File.GetLastWriteTimeUtc(statusPath) < request.Game.StartedAt.UtcDateTime)
            throw new IOException("Update the local scoreboard collector in Settings, then restart Splitgate.");
        if (!Regex.IsMatch(request.Id, "\\A[a-f0-9]{32}\\z")) throw new InvalidDataException("Invalid scoreboard request identity.");
        // Multiple SGL sessions cannot race the shared command file. Manual
        // captures use different nonces and cannot satisfy this request.
        using var gate = new FileStream(Path.Combine(directory, "transport.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        string command = Path.Combine(directory, "request.txt"), temp = command + "." + request.Id + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temp, "capture " + request.Id + " " + runtime, cancel);
            cancel.ThrowIfCancellationRequested();
            File.Move(temp, command, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        string response = Path.Combine(directory, "capture-" + request.Id + ".json");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(timeout);
        try
        {
            while (true)
            {
                deadline.Token.ThrowIfCancellationRequested();
                if (File.Exists(response))
                {
                    var report = Read(response);
                    if ((string?)report["requestId"] != request.Id || (string?)report["runtimeSession"] != runtime)
                        throw new InvalidDataException("Scoreboard response belongs to a different request or game runtime.");
                    if (nativeCounterPilot)
                    {
                        var counters=StatisticsNativeCounters.Capture(request,report);
                        report["nativeCounters"]=counters;
                        if((string?)counters["status"]=="collected")
                        {
                            try { await ResolveContextNamesAsync(counters,report,runtime,deadline.Token); }
                            catch(Exception error)when(error is IOException or InvalidDataException or InvalidOperationException or OperationCanceledException
                                or JsonException or ArgumentException or NullReferenceException or KeyNotFoundException or FormatException or OverflowException)
                            {
                                cancel.ThrowIfCancellationRequested();
                                counters["namesStatus"]="unavailable";counters["namesReason"]=error.Message;
                            }
                        }
                    }
                    return report;
                }
                await Task.Delay(150, deadline.Token);
            }
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        { throw new IOException("The local scoreboard collector did not respond in time."); }
    }
    internal async Task ResolveContextNamesAsync(JsonObject counters,JsonObject capture,string runtime,CancellationToken cancel)
    {
        if((string?)capture["counterNamesProtocol"]!=StatisticsNativeCounters.NamesProfile)
            throw new IOException("Update the local collector to submit native counters.");
        var requested=StatisticsNativeCounters.NameRequests(counters);
        if(requested.Count==0){StatisticsNativeCounters.ResolveNames(counters,requested,[]);return;}
        string id=Guid.NewGuid().ToString("N"),input=Path.Combine(directory,"names-"+id+".txt");
        string command=Path.Combine(directory,"request.txt"),temp=command+"."+id+".tmp";
        var started=DateTimeOffset.UtcNow;
        try
        {
            string body=string.Join('\n',requested.Select(n=>n!["index"]!.ToJsonString()+" "+n["number"]!.ToJsonString()));
            if(Encoding.UTF8.GetByteCount(body)>32768)throw new InvalidDataException("Native name request is too large.");
            await File.WriteAllTextAsync(input,body,new UTF8Encoding(false),cancel);
            await File.WriteAllTextAsync(temp,"names "+id+" "+runtime,new UTF8Encoding(false),cancel);File.Move(temp,command,true);
            string output=Path.Combine(directory,"names-"+id+".json");
            while(!File.Exists(output))await Task.Delay(100,cancel);
            var report=Read(output);
            if((string?)report["requestId"]!=id || (string?)report["runtimeSession"]!=runtime || (string?)report["command"]!="names"
                || (int?)report["protocolVersion"]!=2 || (bool?)report["success"]!=true
                || !DateTimeOffset.TryParse((string?)report["capturedAt"],CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out var captured)
                || captured<started.AddSeconds(-2) || captured>DateTimeOffset.UtcNow.AddSeconds(5)
                || (string?)report["data"]?["profile"]!=StatisticsNativeCounters.NamesProfile || (string?)report["data"]?["status"]!="resolved")
                throw new InvalidDataException("Native context names belong to another request or runtime.");
            StatisticsNativeCounters.ResolveNames(counters,requested,report["data"]!["names"]!.AsArray());
        }
        finally { if(File.Exists(input))File.Delete(input);if(File.Exists(temp))File.Delete(temp); }
    }
}

/// <summary>Validates local evidence; names are never promoted to Discord identities.</summary>
public static class StatisticsScoreboard
{
    public const string VerifiedGameBuild = "619E4753E2F68C721764A19AFE61B01DAEE723BEAA946EF94EC6BB4E0C7C5747";
    public static bool SupportsUpload(JsonObject log, JsonObject attachment) =>
        ((string?)log["mode"]?["family"] is "deathmatch" or "tdm" or "ffa" or "koth" or "takedown" or "arena_royale" or "multiteam_hotzone" or "domination"
         || (string?)attachment["capture"]?["data"]?["modeInfo"]?["name"] is { Length: > 0 })
        && (string?)log["map"] is { Length: > 0 }
        && string.Equals((string?)attachment["capture"]?["data"]?["build"]?["gameExecutableSha256"], VerifiedGameBuild, StringComparison.OrdinalIgnoreCase)
        && Encoding.UTF8.GetByteCount(UploadObservation(log, attachment).ToJsonString()) <= 256 * 1024;
    // FFA can group several independent players under one scoreboard index.
    // Omit only contradictory team awards from the upload, never the local capture.
    internal static void RemoveConflictingFfaAwards(JsonArray rows)
    {
        foreach (var group in rows.OfType<JsonObject>().GroupBy(row => (int)row["teamIndex"]!))
        {
            foreach (var field in new[] { "teamMvps", "bestOnTeam" })
            {
                var awards = group.Where(r => (long?)r["nativeMatchStats"]?["counts"]?[field] == 1).ToArray();
                if (awards.Length < 2) continue;
                foreach (var row in awards)
                {
                    var counts = row["nativeMatchStats"]!["counts"]!.AsObject();
                    counts.Remove(field);
                    if (counts.Count == 0) row.Remove("nativeMatchStats");
                }
            }
        }
    }

    /// <summary>Bounded cloud evidence; metrics and Discord identities are derived by the service.</summary>
    public static JsonObject UploadObservation(JsonObject log, JsonObject attachment)
    {
        if ((string?)attachment["status"] != "attached") throw new InvalidDataException("Only validated attachments can be queued.");
        var report = attachment["capture"]!;
        var data = report["data"]!;
        var board = data["boards"]![0]!;
        var rows = new JsonArray();
        foreach (var team in board["teams"]!.AsArray())
            foreach (var player in team!["players"]!.AsArray())
            {
                var row = new JsonObject {
                    ["rowId"] = (string?)player!["rowId"], ["gameName"] = (string?)player["gameName"],
                    ["isBot"] = (bool?)player["isBot"], ["teamIndex"] = (int?)team["index"],
                    ["cells"] = new JsonArray(player["cells"]!.AsArray().Select(c => (JsonNode?)JsonValue.Create((string?)c!["text"])).ToArray())
                };
                if ((bool?)board["isFreeForAll"] == false && (string?)team["name"] is { Length: > 0 } teamName) row["teamName"] = teamName;
                if ((bool?)board["isFreeForAll"] == false && team["gameTeamId"] is not null) row["gameTeamId"] = team["gameTeamId"]!.DeepClone();
                var native=StatisticsNativeCounters.ProjectRow(report["nativeCounters"] as JsonObject,(string)row["rowId"]!,
                    (bool)row["isBot"]!,(int?)row["gameTeamId"]);
                if(native is not null)row["nativeCounters"]=native;
                var matchStats=StatisticsNativeCounters.ProjectMatchStats(report["nativeCounters"] as JsonObject,(string)row["rowId"]!,
                    (bool)row["isBot"]!,(int?)row["gameTeamId"]);
                // Optional evidence with a different match scope must not make
                // the otherwise valid scoreboard fail server validation.
                if(matchStats is not null && (native is null || JsonNode.DeepEquals(native["context"],matchStats["context"])))
                    row["nativeMatchStats"]=matchStats;
                rows.Add(row);
            }
        var observation = new JsonObject {
            ["schemaVersion"] = 1, ["observationId"] = StatisticsLog.Hash((string)log["observationId"]! + ":scoreboard:1"),
            ["matchKey"] = log["matchKey"]!.DeepClone(), ["source"] = "scoreboard", ["sourceRevision"] = 1,
            ["startedAt"] = null, ["endedAt"] = null, ["clockStatus"] = "unverified",
            ["completion"] = "complete", ["sourceRole"] = "server",
            ["mode"] = new JsonObject { ["family"] = "unknown", ["rulesScope"] = "unknown" },
            ["map"] = log["map"]?.DeepClone(), ["participants"] = new JsonArray(),
            ["scoreboard"] = new JsonObject {
                ["profile"] = "ue4ss-postgame-v1", ["gameBuild"] = (string?)data["build"]?["gameExecutableSha256"],
                ["capturedAt"] = (string?)report["capturedAt"], ["isFreeForAll"] = (bool?)board["isFreeForAll"],
                ["columns"] = board["columns"]!.DeepClone(), ["rows"] = rows
            }
        };
        if ((string?)log["mode"]?["family"] == "arena_royale" && (string?)data["arena"]?["status"] == "resolved")
            observation["scoreboard"]!["arena"] = new JsonObject { ["name"]=(string?)data["arena"]?["name"], ["source"]=(string?)data["arena"]?["source"] };
        if ((string?)data["modeInfo"]?["name"] is { Length: > 0 } modeName)
            observation["scoreboard"]!["modeName"] = modeName;
        if ((string?)data["customMap"]?["status"] == "resolved")
        {
            var map = data["customMap"]!;
            var projected = new JsonObject { ["name"]=(string?)map["name"], ["fileId"]=(string?)map["fileId"],
                ["saveId"]=(string?)map["saveId"], ["source"]=(string?)map["source"] };
            if ((string?)map["author"] is { Length: > 0 } author) projected["author"] = author;
            observation["scoreboard"]!["customMap"] = projected;
        }
        if ((bool?)board["isFreeForAll"] == true) RemoveConflictingFfaAwards(rows);
        // A listen host does not have a remote Join succeeded line.
        var local = board["teams"]!.AsArray().SelectMany(t => t!["players"]!.AsArray())
            .Where(p => p!["isLocalPlayer"] is JsonValue flag && flag.TryGetValue<bool>(out var here) && here && (bool?)p["isBot"] == false).ToArray();
        if (local.Length == 1 && log["playDurationMs"] != null)
            observation["scoreboard"]!["localRowId"] = (string)local[0]!["rowId"]!;
        // Oversized native evidence must not suppress an otherwise valid scoreboard.
        if(Encoding.UTF8.GetByteCount(observation.ToJsonString())>256*1024)
            foreach(var row in rows){row!.AsObject().Remove("nativeCounters");row.AsObject().Remove("nativeMatchStats");}
        return observation;
    }
    static void ValidateLabels(JsonObject data)
    {
        static bool Label(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s)
            && s.Length is > 0 and <= 128 && !s.Any(char.IsControl);
        bool SameWorld(JsonNode node) => (string?)data["world"] is { Length: > 0 } world
            && (string?)data["gameState"] is { Length: > 0 } state
            && (string?)node["world"] == world && (string?)node["gameState"] == state;
        if (data["modeInfo"] is JsonNode mode && (!Label(mode["name"]) || !SameWorld(mode)
            || (string?)mode["source"] != "game_state_variant"))
            throw new InvalidDataException("Gamemode label does not match this postgame world.");
        if ((string?)data["customMap"]?["status"] != "resolved") return;
        var map = data["customMap"]!;
        bool Id(string key) => (string?)map[key] is string s && Guid.TryParseExact(s,"D",out var id) && id != Guid.Empty;
        if (!Label(map["name"]) || map["author"] is not null && !Label(map["author"]) || !SameWorld(map)
            || (string?)map["source"] != "host_lobby_map_file_ids" || !Id("fileId") || !Id("saveId")
            || new[] { "selectedFileId", "loadedFileId" }.Any(k => !string.Equals((string?)map[k],(string?)map["fileId"],StringComparison.OrdinalIgnoreCase))
            || new[] { "selectedSaveId", "loadedSaveId" }.Any(k => !string.Equals((string?)map[k],(string?)map["saveId"],StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Custom map title does not match the loaded map file and save IDs.");
    }
    public static JsonObject LocalTiming(JsonObject? boundary)
    {
        string? start = (string?)boundary?["startedAtRaw"], end = (string?)boundary?["endedAtRaw"];
        string[] formats = ["yyyy.MM.dd-HH.mm.ss:fff", "yyyy.MM.dd-HH.mm.ss:ffff", "yyyy.MM.dd-HH.mm.ss:fffff", "yyyy.MM.dd-HH.mm.ss:ffffff"];
        double? duration = null;
        if (DateTimeOffset.TryParseExact(start, formats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var began)
            && DateTimeOffset.TryParseExact(end, formats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var ended)
            && ended >= began && ended - began < TimeSpan.FromDays(1)) duration = (ended - began).TotalSeconds;
        return new JsonObject { ["startedAtRaw"] = start, ["endedAtRaw"] = end, ["durationSeconds"] = duration, ["clockStatus"] = "unverified_game_log" };
    }
    static string MapAsset(string value)
    {
        value = value.Split('?')[0];
        int dot = value.LastIndexOf('.');
        return dot > value.LastIndexOf('/') ? value[..dot] : value;
    }
    public static JsonObject Attach(JsonObject log, ScoreboardCaptureRequest request, JsonObject report)
    {
        if ((string?)log["observationId"] != request.ObservationId || (string?)log["matchKey"]?["sourceGenerationId"] != request.Game.Generation
            || (string?)log["completion"] != "complete" || (string?)log["sourceRole"] != "server" || (string?)log["finishReason"] != "postgame"
            || (bool?)log["authorityLost"] != false) throw new InvalidDataException("No complete authoritative log match for this capture.");
        if ((int?)report["schemaVersion"] != 1 || (int?)report["protocolVersion"] != 2 || (string?)report["requestId"] != request.Id
            || (string?)report["command"] != "capture" || (bool?)report["success"] != true
            || !DateTimeOffset.TryParseExact((string?)report["capturedAt"], "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var capturedAt)
            || capturedAt < request.RequestedAt.AddSeconds(-2) || capturedAt > DateTimeOffset.UtcNow.AddSeconds(5))
            throw new InvalidDataException("Invalid or stale scoreboard response.");
        var data = report["data"] as JsonObject ?? throw new InvalidDataException("Missing scoreboard data.");
        if ((string?)data["status"] != "captured" || (bool?)data["localOnly"] != true || (bool?)data["hostAuthority"] != true
            || (string?)data["phase"] != "Experience.Name.PostGame"
            || !string.Equals((string?)data["build"]?["gameExecutableSha256"], request.Game.ExecutableSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Scoreboard host, phase or game build could not be verified.");
        string? map = (string?)log["map"];
        string? asset = (string?)data["mapAsset"];
        if (map is not null && (asset is null || !string.Equals(MapAsset(map), MapAsset(asset), StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Scoreboard map does not match the log match.");
        ValidateLabels(data);
        if ((string?)data["arena"]?["status"] == "resolved" &&
            ((string?)log["mode"]?["family"] != "arena_royale" || (string?)data["arena"]?["name"] is not { Length: > 0 and <= 128 } arenaName
             || arenaName.Any(char.IsControl) || (string?)data["arena"]?["source"] is not ("voted_zone" or "current_zone")
             || (string?)data["arena"]?["world"] != "World " + asset + "." + asset!.Split('/').Last()
             || (string?)data["gameState"] is not { Length: > 0 } || (string?)data["arena"]?["gameState"] != (string?)data["gameState"]))
            throw new InvalidDataException("Arena metadata does not match this postgame world.");
        if (data["boards"] is not JsonArray { Count: 1 } boards || boards[0] is not JsonObject board
            || board["columns"] is not JsonArray { Count: > 0 and <= 32 } columns
            || board["teams"] is not JsonArray { Count: > 0 and <= 32 } teams || board["isFreeForAll"] is not JsonValue ffa || !ffa.TryGetValue<bool>(out _)
            || columns.Any(c => c is not JsonValue value || !value.TryGetValue<string>(out var label) || label.Length > 128))
            throw new InvalidDataException("Invalid scoreboard layout.");
        var rows = new List<JsonObject>();
        foreach (var team in teams)
        {
            if (team?["index"] is not JsonValue index || !index.TryGetValue<int>(out int group) || group is < 1 or > 32
                || team["name"] is not null && (team["name"] is not JsonValue named || !named.TryGetValue<string>(out string? teamName) || teamName.Length is < 1 or > 128 || teamName.Any(char.IsControl)))
                throw new InvalidDataException("Invalid scoreboard team.");
            if (team["gameTeamId"] is not null && (team["gameTeamId"] is not JsonValue teamId || !teamId.TryGetValue<int>(out int id) || id is < 0 or > 31))
                throw new InvalidDataException("Invalid game team ID.");
            if (team?["players"] is not JsonArray { Count: <= 64 } players) throw new InvalidDataException("Invalid scoreboard roster.");
            foreach (var player in players)
            {
                if (player is not JsonObject row || row["cells"] is not JsonArray { Count: > 0 and <= 32 } cells || cells.Count < columns.Count
                    || (string?)row["rowId"] is not { Length: > 0 and <= 64 } || (string?)row["sourceObject"] is not { Length: > 0 and <= 2048 }
                    || (string?)row["gameName"] is not { Length: > 0 and <= 128 } name || name.Any(char.IsControl)
                    || row["isBot"] is not JsonValue bot || !bot.TryGetValue<bool>(out _)) throw new InvalidDataException("Invalid scoreboard row.");
                for (int i = 0; i < cells.Count; i++)
                {
                    var cell = cells[i];
                    if ((int?)cell?["index"] != i + 1 || (string?)cell?["text"] is not { Length: <= 256 }
                        || i < columns.Count && ((string?)cell?["label"] != (string?)columns[i] || (bool?)cell?["unlabeled"] != false)
                        || i >= columns.Count && (cell?["label"] != null || (bool?)cell?["unlabeled"] != true))
                        throw new InvalidDataException("Invalid scoreboard cell labels or values.");
                }
                rows.Add(row);
            }
        }
        if (teams.Select(t => (int)t!["index"]!).Distinct().Count() != teams.Count || rows.Count is < 1 or > 64 || rows.Count != (int?)data["playerCount"]
            || rows.Select(r => (string)r["rowId"]!).Distinct(StringComparer.Ordinal).Count() != rows.Count
            || rows.Select(r => (string)r["sourceObject"]!).Distinct(StringComparer.Ordinal).Count() != rows.Count)
            throw new InvalidDataException("Duplicate or inconsistent scoreboard rows.");
        var gameTeamIds = teams.Where(t => t!["gameTeamId"] is not null).Select(t => (int)t!["gameTeamId"]!).ToArray();
        if (gameTeamIds.Distinct().Count() != gameTeamIds.Length) throw new InvalidDataException("Duplicate game team IDs.");
        var links = new JsonArray();
        var participants = log["participants"]?.AsArray() ?? [];
        static bool NameMatches(string observed, string logged) => observed == logged || observed.Length == 20 && logged.StartsWith(observed, StringComparison.Ordinal);
        foreach (var row in rows)
        {
            string name = (string)row["gameName"]!;
            var candidates = participants.Where(p => (string?)p?["displayName"] is string other && NameMatches(name, other)).ToArray();
            bool unique = candidates.Length == 1 && rows.Count(r => NameMatches((string)r["gameName"]!, (string)candidates[0]!["displayName"]!)) == 1 && (bool)row["isBot"]! == false;
            links.Add(new JsonObject { ["rowId"] = (string)row["rowId"]!, ["logParticipantId"] = unique ? (string?)candidates[0]?["id"] : null,
                ["evidence"] = unique ? "unique_observed_name" : "unresolved", ["discordIdentityVerified"] = false });
        }
        return new JsonObject { ["status"] = "attached", ["localOnly"] = true, ["requestId"] = request.Id,
            ["association"] = new JsonObject { ["method"] = "live_postgame_request", ["sourceGenerationId"] = request.Game.Generation,
                ["matchEndOffset"] = request.EndOffset, ["gameProcessId"] = request.Game.ProcessId,
                ["gameStartedAt"] = request.Game.StartedAt.ToString("O"), ["requestedAt"] = request.RequestedAt.ToString("O"),
                ["mapCheck"] = map is null ? "unavailable" : "matched" },
            ["participantLinks"] = links, ["capture"] = report.DeepClone() };
    }
}

/// <summary>One live match request at a time; parser boundaries cancel obsolete work.</summary>
public sealed class StatisticsScoreboardSession : IAsyncDisposable
{
    readonly Func<ScoreboardCaptureRequest, CancellationToken, Task<JsonObject>> capture;
    readonly Action<string> status;
    readonly TimeSpan settleDelay, retryDelay;
    readonly bool uploadEnabled;
    CancellationTokenSource? activeCancel;
    Task<(ScoreboardCaptureRequest Request, JsonObject Report)>? active;
    string? activeId;
    StatisticsJournal? activeJournal;
    public StatisticsScoreboardSession(Func<ScoreboardCaptureRequest, CancellationToken, Task<JsonObject>> capture, Action<string> status,
        TimeSpan? settleDelay = null, TimeSpan? retryDelay = null, bool uploadEnabled = false)
    {
        this.capture = capture; this.status = status;
        this.settleDelay = settleDelay ?? TimeSpan.FromSeconds(2);
        this.retryDelay = retryDelay ?? TimeSpan.FromSeconds(2);
        this.uploadEnabled = uploadEnabled;
    }
    async Task<(ScoreboardCaptureRequest, JsonObject)> Capture((string Id, long EndOffset, JsonObject Log) target, StatisticsGameSession game, CancellationToken cancel)
    {
        await Task.Delay(settleDelay, cancel);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            cancel.ThrowIfCancellationRequested();
            var request = new ScoreboardCaptureRequest(Guid.NewGuid().ToString("N"), target.Id, target.EndOffset, game, DateTimeOffset.UtcNow);
            var report = await capture(request, cancel);
            if ((bool?)report["success"] == true && (string?)report["data"]?["status"] == "captured") return (request, report);
            if (attempt < 2) await Task.Delay(retryDelay, cancel);
        }
        throw new IOException("Postgame scoreboard data was not ready after three attempts.");
    }
    public async Task TickAsync(StatisticsJournal journal, StatisticsGameSession game, CancellationToken cancel)
    {
        var target = journal.ScoreboardPending();
        if (active is not null && (target?.Id != activeId || !ReferenceEquals(journal, activeJournal)))
            await CancelAsync("The postgame boundary changed");
        if (active is { IsCompleted: true })
        {
            string id = activeId!;
            try
            {
                var result = await active;
                cancel.ThrowIfCancellationRequested();
                if (target is null || target.Value.Id != id || result.Request.EndOffset != target.Value.EndOffset || result.Request.Game != game) throw new InvalidDataException("Capture session changed.");
                var merged = StatisticsScoreboard.Attach(target.Value.Log, result.Request, result.Report);
                bool queueUpload = uploadEnabled && StatisticsScoreboard.SupportsUpload(target.Value.Log, merged);
                if (journal.SaveScoreboard(id, merged, queueUpload))
                {
                    Export(journal, id);
                    status(queueUpload ? "Scoreboard saved locally and queued for community statistics." : "Scoreboard attached locally. Cloud scoreboard collection is disabled or this mode/build is not supported.");
                }
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
            catch (Exception error) when (error is IOException or InvalidDataException or InvalidOperationException or JsonException or UnauthorizedAccessException or FormatException)
            {
                journal.SaveScoreboard(id, new JsonObject { ["status"] = error is InvalidDataException ? "rejected" : "unavailable", ["reason"] = error.Message });
                Export(journal, id);
                status("Game-log stats collected. Local scoreboard unavailable: " + error.Message);
            }
            finally { Clear(); }
            return;
        }
        if (active is null && target is { } next)
        {
            cancel.ThrowIfCancellationRequested();
            journal.SaveScoreboard(next.Id, new JsonObject { ["status"] = "capturing" });
            activeId = next.Id; activeJournal = journal;
            activeCancel = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            active = Capture(next, game, activeCancel.Token);
            status("Match ended. Capturing its local postgame scoreboard…");
        }
    }
    void Clear() { activeCancel?.Dispose(); activeCancel = null; active = null; activeId = null; activeJournal = null; }
    async Task CancelAsync(string reason)
    {
        activeCancel?.Cancel();
        try { if (active is not null) await active; } catch (Exception error) when (error is OperationCanceledException or IOException or InvalidDataException or InvalidOperationException or JsonException or UnauthorizedAccessException) { }
        if (activeJournal is not null && activeId is not null)
        {
            activeJournal.SaveScoreboard(activeId, new JsonObject { ["status"] = "cancelled", ["reason"] = reason });
            Export(activeJournal, activeId);
        }
        Clear();
    }
    void Export(StatisticsJournal journal, string id)
    {
        try { journal.ExportLocalMatch(id); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { status("Local match retained in its statistics journal; JSON export could not be written."); }
    }
    public async ValueTask DisposeAsync() => await CancelAsync("Hosting collection stopped");
}
