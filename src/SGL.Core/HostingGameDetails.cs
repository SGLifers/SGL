using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SGL.Core;

public enum HostingReadKind { Snapshot, Activity, FinalXp, SnapshotWithXp }

public sealed record HostingGameDetails(string Mode, string Map, string Source, string LobbyCode="", string LobbyName="")
{
    public static HostingGameDetails Unknown => new("", "", "");
    public HostControlState? Controls { get; init; }
}

/// <summary>Small, nonce-correlated reads on a separate channel from final scoreboard capture.</summary>
public sealed class HostingGameReader(string? output = null)
{
    readonly string directory = Path.GetFullPath(output ?? ScoreboardFileCapture.DefaultDirectory);

    public static HostingGameDetails Parse(JsonObject data)
    {
        if ((string?)data["status"] != "resolved" || (string?)data["source"] is not ("current_game_world" or "current_game_instance")) return HostingGameDetails.Unknown;
        string code="",name="";
        if(data["lobby"] is JsonObject lobby && (string?)lobby["source"]=="local_player_lobby_config" && (bool?)lobby["host"]==true
            && (string?)data["gameInstance"] is {Length:>0 and <=512} instance && (string?)lobby["gameInstance"]==instance)
        {
            try { code=HostingAnnouncements.Code((string?)lobby["code"]??"");name=HostingAnnouncements.LobbyName((string?)lobby["name"]??""); }
            catch { code="";name=""; }
        }
        if ((string?)data["source"]!="current_game_world" || (string?)data["world"] is not {Length:>0 and <=512} world)
            return code.Length>0?new("","","memory",code,name){Controls=data["controls"] is null?null:HostControlState.Parse(data["controls"])}:HostingGameDetails.Unknown;
        string Clean(JsonNode? value)
        {
            try { return HostingAnnouncements.Gamemode((string?)value ?? ""); }
            catch { return ""; }
        }
        string mode = (string?)data["modeInfo"]?["world"] == world
            && (string?)data["modeInfo"]?["source"] == "game_state_variant" ? Clean(data["modeInfo"]?["name"]) : "";
        string map = "";
        if (data["customMap"] is JsonObject custom && (string?)custom["status"] == "resolved"
            && (string?)custom["world"] == world && (string?)custom["source"] == "host_lobby_map_file_ids"
            && Guid.TryParse((string?)custom["fileId"], out var file) && file != Guid.Empty
            && Guid.TryParse((string?)custom["saveId"], out var save) && save != Guid.Empty
            && new[] { "loadedFileId", "selectedFileId" }.All(k => Guid.TryParse((string?)custom[k], out var id) && id == file)
            && new[] { "loadedSaveId", "selectedSaveId" }.All(k => Guid.TryParse((string?)custom[k], out var id) && id == save))
            map = Clean(custom["name"]);
        else if (world.Contains("Hangman", StringComparison.OrdinalIgnoreCase))
        {
            if ((string?)data["arena"]?["status"] == "resolved" && (string?)data["arena"]?["world"] == world
                && (string?)data["arena"]?["source"] is "voted_zone" or "current_zone") map = Clean(data["arena"]?["name"]);
        }
        else if (!world.Contains("WetOcean", StringComparison.OrdinalIgnoreCase) && !world.Contains("Wet_Ocean", StringComparison.OrdinalIgnoreCase))
        {
            int start = world.IndexOf('/');
            if (start >= 0 && world[start..].Contains("/MAP_", StringComparison.OrdinalIgnoreCase)) map = Clean(JsonValue.Create(StatisticsStatus.Map(world[start..])));
        }
        return new(mode, map, "memory",code,name){Controls=data["controls"] is null?null:HostControlState.Parse(data["controls"])};
    }

    public async Task<HostingGameDetails> ReadAsync(StatisticsGameSession game, CancellationToken cancel = default, HostingReadKind kind=HostingReadKind.Snapshot)
    {
        if (!game.ExecutableSha256.Equals(StatisticsScoreboard.VerifiedGameBuild, StringComparison.OrdinalIgnoreCase)) return HostingGameDetails.Unknown;
        string statusPath = Path.Combine(directory, "status.json");
        if (!File.Exists(statusPath) || File.GetLastWriteTimeUtc(statusPath) < game.StartedAt.UtcDateTime) return HostingGameDetails.Unknown;
        var status = ScoreboardFileCapture.Read(statusPath);
        string? runtime = (string?)status["runtimeSession"];
        if ((int?)status["hostingProtocol"] != 1 || runtime is null || !Regex.IsMatch(runtime, "\\A[A-Za-z0-9_-]{1,96}\\z")) return HostingGameDetails.Unknown;
        string command=kind switch {HostingReadKind.Activity=>"activity",HostingReadKind.FinalXp=>"hostxp",HostingReadKind.SnapshotWithXp=>"hostingxp",_=>"hosting"};
        if(kind!=HostingReadKind.Snapshot && (int?)status["hostingReadProtocol"]!=2)return HostingGameDetails.Unknown;
        string id = Guid.NewGuid().ToString("N"), request = Path.Combine(directory, "hosting-request.txt"), temp = request + "." + id + ".tmp";
        string response = Path.Combine(directory, command+"-" + id + ".json");
        DateTimeOffset started = DateTimeOffset.UtcNow;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            await File.WriteAllTextAsync(temp, command+" " + id + " " + runtime, timeout.Token);
            File.Move(temp, request, true);
            while (!File.Exists(response)) await Task.Delay(100, timeout.Token);
            var report = ScoreboardFileCapture.Read(response);
            if ((int?)report["protocolVersion"] != 2 || (string?)report["command"] != command
                || (string?)report["requestId"] != id || (string?)report["runtimeSession"] != runtime || (bool?)report["success"] != true
                || !DateTimeOffset.TryParse((string?)report["capturedAt"], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var captured)
                || captured < started.AddSeconds(-2) || captured > DateTimeOffset.UtcNow.AddSeconds(5)) return HostingGameDetails.Unknown;
            var details=Parse(report["data"]!.AsObject());
            return details.Controls is { } controls ? details with {Controls=controls with {RuntimeSession=runtime}} : details;
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
            if (File.Exists(response)) File.Delete(response);
        }
    }
}
