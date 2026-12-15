using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SGL.Core;

public enum HostingReadKind { Snapshot, Activity, FinalXp, SnapshotWithXp, Membership, Roster, FinalKills, SnapshotWithKills }

public sealed record HostingGameDetails(string Mode, string Map, string Source, string LobbyCode="", string LobbyName="")
{
    public static HostingGameDetails Unknown => new("", "", "");
    public HostControlState? Controls { get; init; }
    public HostingMembership? Membership {get;init;}
}

/// <summary>Small, nonce-correlated reads on a separate channel from final scoreboard capture.</summary>
public sealed class HostingGameReader(string? output = null)
{
    readonly string directory = Path.GetFullPath(output ?? ScoreboardFileCapture.DefaultDirectory);
    readonly SemaphoreSlim serial=new(1,1);

    public static HostingGameDetails Parse(JsonObject data)
    {
        HostingMembership? membership=null;
        if(data["membership"] is JsonObject m && (string?)m["source"]=="local_player_lobby_membership"
            && (string?)data["gameInstance"] is {Length:>0 and <=512} gi && (string?)m["gameInstance"]==gi)
        {
            try
            {
                string state=(string?)m["state"]??"",memberCode=(string?)m["code"]??"";
                if(state is "host" or "member")memberCode=HostingAnnouncements.Code(memberCode);
                else memberCode="";
                if(state is "host" or "member" or "none" or "other")membership=new(state,memberCode,HostControlState.Text(gi,512)){GameState=HostControlState.Text((string?)m["gameState"]??"",512,true),Experience=HostControlState.Text((string?)m["experience"]??"",160,true)};
            }
            catch(InvalidDataException){ }
        }
        var empty=membership==null?HostingGameDetails.Unknown:new HostingGameDetails("","","memory"){Membership=membership};
        if ((string?)data["status"] != "resolved" || (string?)data["source"] is not ("current_game_world" or "current_game_instance")) return empty;
        string code="",name="";
        if(data["lobby"] is JsonObject lobby && (string?)lobby["source"]=="local_player_lobby_config" && (bool?)lobby["host"]==true
            && (string?)data["gameInstance"] is {Length:>0 and <=512} instance && (string?)lobby["gameInstance"]==instance)
        {
            try { code=HostingAnnouncements.Code((string?)lobby["code"]??"");name=HostingAnnouncements.LobbyName((string?)lobby["name"]??""); }
            catch { code="";name=""; }
        }
        if ((string?)data["source"]!="current_game_world" || (string?)data["world"] is not {Length:>0 and <=512} world)
            return code.Length>0 || data["controls"]?["phase"]?.GetValue<string>()=="menu"?new("","","memory",code,name){Membership=membership,Controls=data["controls"] is null?null:HostControlState.Parse(data["controls"])}:empty;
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
        return new(mode, map, "memory",code,name){Membership=membership,Controls=data["controls"] is null?null:HostControlState.Parse(data["controls"])};
    }

    public async Task<HostingGameDetails> ReadAsync(StatisticsGameSession game, CancellationToken cancel = default, HostingReadKind kind=HostingReadKind.Snapshot)
    {
        await serial.WaitAsync(cancel);
        try {return await ReadCoreAsync(game,cancel,kind);}
        finally {serial.Release();}
    }
    async Task<HostingGameDetails> ReadCoreAsync(StatisticsGameSession game,CancellationToken cancel,HostingReadKind kind)
    {
        if (!game.ExecutableSha256.Equals(StatisticsScoreboard.VerifiedGameBuild, StringComparison.OrdinalIgnoreCase)) return HostingGameDetails.Unknown;
        string statusPath = Path.Combine(directory, "status.json");
        if (!File.Exists(statusPath) || File.GetLastWriteTimeUtc(statusPath) < game.StartedAt.UtcDateTime) return HostingGameDetails.Unknown;
        var status = ScoreboardFileCapture.Read(statusPath);
        string? runtime = (string?)status["runtimeSession"];
        if ((int?)status["hostingProtocol"] != 1 || runtime is null || !Regex.IsMatch(runtime, "\\A[A-Za-z0-9_-]{1,96}\\z")) return HostingGameDetails.Unknown;
        string command=kind switch {HostingReadKind.Activity=>"activity",HostingReadKind.FinalXp=>"hostxp",HostingReadKind.SnapshotWithXp=>"hostingxp",HostingReadKind.Membership=>"membership",HostingReadKind.Roster=>"roster",HostingReadKind.FinalKills=>"hostkills",HostingReadKind.SnapshotWithKills=>"hostingkills",_=>"hosting"};
        if(kind!=HostingReadKind.Snapshot && (int?)status["hostingReadProtocol"]!=2)return HostingGameDetails.Unknown;
        if(kind==HostingReadKind.Membership && (int?)status["membershipProtocol"]!=1)return HostingGameDetails.Unknown;
        if(kind==HostingReadKind.Roster && (int?)status["hostingRosterProtocol"]!=1)return HostingGameDetails.Unknown;
        if(kind is HostingReadKind.FinalKills or HostingReadKind.SnapshotWithKills && (int?)status["hostingKillsProtocol"]!=1)return HostingGameDetails.Unknown;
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
            return details with {Controls=details.Controls is {} controls?controls with {RuntimeSession=runtime}:null,
                Membership=details.Membership is {} member?member with {RuntimeSession=runtime,ObservationId=id,CapturedAt=captured}:null};
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
            if (File.Exists(response)) File.Delete(response);
        }
    }
}
