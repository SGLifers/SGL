using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace SGL.Core;

public sealed record HostPlayer(string Id,string Name,int TeamId,bool IsBot,bool IsHost,bool IsSpectator)
{
    public string ConnectionId { get; init; }="";
    public HostActivity? Activity { get; init; }
    public bool CanSpectate { get; init; }
    public bool CanPlay { get; init; }
}
public sealed record HostActivity(int IdleSeconds,long Token);
public sealed record HostTeam(int Id,string Name,bool IsSpectator);
public sealed record HostControlResult(string Status,string Message)
{
    public string RequestId { get; init; }="";
}
public sealed record HostSelection(string Id,string Status,string Message);

public sealed record HostControlState(string Phase,string Instance,string State,string Code,int Visibility,int? BotCount,
    HostPlayer[] Players,HostTeam[] Teams,string[] Actions,string Message)
{
    public string RuntimeSession { get; init; }="";
    public bool BotCanInitialize { get; init; }
    public bool BotSettingsSupported { get; init; }
    public int? LobbyCapacity { get; init; }
    public bool BotLobbySupported { get; init; }
    public bool BotFillSupported { get; init; }
    public bool BotTeamBalanceSupported { get; init; }
    public bool? BotAutoRebalance { get; init; }
    public IReadOnlyDictionary<string,long>? FinalKills {get;init;}
    public bool ModerationSupported { get; init; }
    public bool? IsFreeForAll { get; init; }
    public IReadOnlyDictionary<string,long>? FinalXp { get; init; }
    public string Experience { get; init; }="";
    public HostSelection? Selection { get; init; }
    public bool RotationSupported { get; init; }
    public bool CreationSupported {get;init;}
    public bool JoinBalanceSupported {get;init;}
    public bool TeamShuffleSupported {get;init;}
    public bool Postgame => Experience.Contains("postgame",StringComparison.OrdinalIgnoreCase) || Experience.Contains("postmatch",StringComparison.OrdinalIgnoreCase);
    public const string Profile="sgl-host-controls-v1";
    public static readonly string[] KnownActions=["start","restart","end","kick","bots","team","spectate","visibility","select","return","create","shuffle"];
    public static HostControlState Unavailable(string message="Waiting for your hosted game lobby.")=>new("unavailable","","","",0,null,[],[],[],message);
    public bool Allows(string action)=>Actions.Contains(action,StringComparer.Ordinal);
    public static string Text(string value,int limit,bool empty=false)
    {
        if ((!empty && value.Length==0) || value.Length>limit || value.Any(c=>char.IsControl(c) || char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator))
            throw new InvalidDataException("Invalid host-control text.");
        return value;
    }
    public static HostControlState Parse(JsonNode? node)
    {
        try
        {
            var v=node?.AsObject()??throw new InvalidDataException("Host controls are not available in this collector.");
            if((string?)v["profile"]!=Profile || (bool?)v["host"]!=true)return Unavailable((string?)v["message"]??"Host controls are available only in your own lobby.");
            string phase=(string?)v["phase"]??"";
            if(phase is not ("lobby" or "match" or "menu"))throw new InvalidDataException("Unknown hosting phase.");
            string instance=Text((string?)v["instance"]??"",512),state=Text((string?)v["state"]??"",512,true),code=(string?)v["code"]??"";
            if(code.Length>0)code=HostingAnnouncements.Code(code);
            if(phase=="lobby" && code.Length==0 || phase=="match" && state.Length==0)throw new InvalidDataException("Missing host context.");
            var rows=v["players"]!.AsArray();var groups=v["teams"]!.AsArray();var available=v["actions"]!.AsArray();
            if(rows.Count>64 || groups.Count>32 || available.Count>KnownActions.Length)throw new InvalidDataException("Host snapshot exceeds limits.");
            var players=rows.Select(p=>new HostPlayer(Text((string?)p!["id"]??"",512),Text((string?)p["name"]??"",160),
                (int)p["teamId"]!,(bool)p["isBot"]!,(bool)p["isHost"]!,(bool)p["isSpectator"]!)
                {CanSpectate=(bool?)p["canSpectate"]==true,CanPlay=(bool?)p["canPlay"]==true,ConnectionId=Text((string?)p["connectionId"]??"",80,true),Activity=p["activity"] is JsonObject activity
                    && (int?)activity["idleSeconds"] is >=0 and <=604800 && (long?)activity["token"] is >0 and <=9007199254740991
                    ?new((int)activity["idleSeconds"]!,(long)activity["token"]!):null}).ToArray();
            var teams=groups.Select(t=>new HostTeam((int)t!["id"]!,Text((string?)t["name"]??"",120),(bool)t["isSpectator"]!)).ToArray();
            var actions=available.Select(a=>(string)a!).ToArray();
            if(players.Select(p=>p.Id).Distinct().Count()!=players.Length || teams.Select(t=>t.Id).Distinct().Count()!=teams.Length
                || players.Any(p=>p.TeamId is <0 or >255 || p.ConnectionId.Length>0 && !System.Text.RegularExpressions.Regex.IsMatch(p.ConnectionId,"\\AIpConnection_[0-9]{1,20}\\z")) || teams.Any(t=>t.Id is <0 or >255)
                || players.Where(p=>p.ConnectionId.Length>0).Select(p=>p.ConnectionId).Distinct().Count()!=players.Count(p=>p.ConnectionId.Length>0)
                || actions.Distinct().Count()!=actions.Length || actions.Any(a=>!KnownActions.Contains(a)))throw new InvalidDataException("Ambiguous host snapshot.");
            if(phase=="menu" && (actions.Any(a=>a!="create") || players.Length>0 || teams.Length>0 || code.Length>0 || state.Length>0))throw new InvalidDataException("Invalid menu controls.");
            int visibility=(int?)v["visibility"]??0;int? bots=(int?)v["botCount"];
            if(visibility is <0 or >3 || bots is <0 or >64)throw new InvalidDataException("Invalid host configuration.");
            HostSelection? selection=null;
            Dictionary<string,long>? xp=null;
            Dictionary<string,long>? kills=null;
            if(v["finalKills"] is JsonArray killRows)
            {
                if(killRows.Count>64)throw new InvalidDataException("Oversized kills board.");
                kills=new(StringComparer.Ordinal);
                foreach(var row in killRows){string player=Text((string?)row?["id"]??"",512);long k=(long?)row?["kills"]??-1;
                    if(k is <0 or >1000000000 || !kills.TryAdd(player,k))throw new InvalidDataException("Invalid kills board.");}
            }
            if(v["finalXp"] is JsonArray final)
            {
                if(final.Count>64)throw new InvalidDataException("Oversized final XP board.");
                xp=new(StringComparer.Ordinal);
                foreach(var row in final)
                {
                    string player=Text((string?)row?["id"]??"",512);long value=(long?)row?["xp"]??-1;
                    if(value is <0 or >1000000000 || !xp.TryAdd(player,value))throw new InvalidDataException("Invalid final XP board.");
                }
            }
            if(v["selection"] is JsonObject selected)
            {
                string id=(string?)selected["id"]??"",status=(string?)selected["status"]??"";
                if(!System.Text.RegularExpressions.Regex.IsMatch(id,"\\A[a-f0-9]{32}\\z") || status is not ("pending" or "verified" or "rejected"))throw new InvalidDataException("Invalid lobby selection status.");
                selection=new(id,status,Text((string?)selected["message"]??"",256,true));
            }
            return new(phase,instance,state,code,visibility,bots,players,teams,actions,Text((string?)v["message"]??"",256,true))
                {LobbyCapacity=v["lobbyCapacity"] is JsonValue limit && limit.TryGetValue<int>(out int size) && size is >=1 and <=64 ? size : null,
                 BotLobbySupported=(int?)v["botLobbyProtocol"]==1,
                 JoinBalanceSupported=(int?)v["joinBalanceProtocol"]==1,TeamShuffleSupported=(int?)v["teamShuffleProtocol"]==2,IsFreeForAll=(bool?)v["isFreeForAll"],ModerationSupported=(int?)v["moderationProtocol"]==1,FinalXp=xp,FinalKills=kills,BotCanInitialize=(bool?)v["botCanInitialize"]==true,BotFillSupported=(int?)v["botFillProtocol"]==1,BotTeamBalanceSupported=(int?)v["botTeamBalanceProtocol"]==1,BotSettingsSupported=(int?)v["botSettingsProtocol"]==1 && v["botAutoRebalance"] is JsonValue b && b.TryGetValue<bool>(out _),BotAutoRebalance=(bool?)v["botAutoRebalance"],Experience=Text((string?)v["experience"]??"",160,true),Selection=selection,CreationSupported=(int?)v["creationProtocol"]==2,RotationSupported=(int?)v["rotationProtocol"]==1};
        }
        catch(Exception error) when(error is InvalidDataException or InvalidOperationException or FormatException or OverflowException or NullReferenceException or ArgumentException)
        {return Unavailable("Host controls are not ready. Refresh after the game lobby loads.");}
    }
    public string Command(string nonce,long expires,string action,string target="",string value="",string reason="")
    {
        if(!Allows(action) || !System.Text.RegularExpressions.Regex.IsMatch(nonce,"\\A[a-f0-9]{32}\\z") || expires<=0)throw new InvalidDataException("This host action is not available.");
        Text(target,action is "select" or "create"?120:512,true);Text(reason,action is "select" or "create"?180:120,true);Text(value,action is "select" or "create"?120:action is "kick" or "spectate"?80:16,true);
        if(reason=="SGL-SHUFFLE" && (action!="team" || Phase!="lobby" || !TeamShuffleSupported || IsFreeForAll!=false || Players.SingleOrDefault(p=>p.Id==target) is not {IsBot:false,IsSpectator:false}))
            throw new InvalidDataException("This player is no longer eligible for a lobby team shuffle.");
        if(action=="shuffle" && (Phase!="lobby" || !TeamShuffleSupported || IsFreeForAll!=false || target.Length>0 || value.Length>0 || reason.Length>0))
            throw new InvalidDataException("Native team shuffling requires a supported team lobby.");
        if(action is "kick" or "team" or "spectate")
        {
            var player=Players.SingleOrDefault(p=>p.Id==target)??throw new InvalidDataException("Refresh the player roster before trying again.");
            if(action=="team" && reason.StartsWith("SGL-JOIN:",StringComparison.Ordinal))
            {
                if(!JoinBalanceSupported || IsFreeForAll!=false || player.IsHost || player.IsBot || player.IsSpectator ||
                    Phase=="match" && (player.ConnectionId.Length==0 || Experience!="Experience.Name.Primary") ||
                    !int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out int destination) ||
                    !Teams.Any(t=>t.Id==destination && !t.IsSpectator) || destination==player.TeamId ||
                    new JoinTeamMove(player,destination,reason.EndsWith(":H",StringComparison.Ordinal)).Guard!=reason)
                    throw new InvalidDataException("That player is no longer eligible for automatic team placement.");
            }
            if(action=="spectate" && (!player.CanSpectate || player.IsSpectator || player.IsBot))throw new InvalidDataException("Moving this player to Spectators is not available.");
            if(action=="team" && player.IsSpectator && Phase=="match" && !player.CanPlay)throw new InvalidDataException("Return this spectator to play from the custom lobby.");
            if(action=="kick" && (player.IsHost || player.IsBot))throw new InvalidDataException("The local host and bots cannot be kicked with this action.");
            if(action is "kick" or "spectate")
            {
                if(value.Length>0 && value!=player.ConnectionId)throw new InvalidDataException("The player connection changed. Refresh before trying again.");
                value=player.ConnectionId;
                if(value.Length>0 && !System.Text.RegularExpressions.Regex.IsMatch(value,"\\AIpConnection_[0-9]{1,20}\\z"))throw new InvalidDataException("Unverified player connection.");
            }
        }
        else if(action is "select" or "create")
        {
            HostingRotation.Name(target);HostingRotation.Name(value);
            if(action=="select" && Phase!="lobby" || action=="create" && (Phase!="menu" || !CreationSupported))throw new InvalidDataException("Restart Splitgate after updating the collector, then open Custom Games to create a lobby.");
            if(reason.Length>0)
            {
                if(!HostingRotation.ValidMapId(reason))throw new InvalidDataException("Choose an available map identity.");
                if(Guid.TryParse(reason,out var file))
                {
                    if(file==Guid.Empty)throw new InvalidDataException("Choose an available map identity.");
                    reason=file.ToString("D");
                }
            }
        }
        else if(target.Length>0)throw new InvalidDataException("Unexpected player target.");
        if(action=="return" && (Phase!="match" || !Postgame || value.Length>0 || reason.Length>0))throw new InvalidDataException("Return to lobby is available after the match ends.");
        if(action=="bots" && (!int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out int count) || count is <0 or >64))throw new InvalidDataException("Choose between 0 and 64 bots.");
        if(action=="bots" && reason=="fill:lobby" && (!BotLobbySupported || !BotTeamBalanceSupported || value is not ("0" or "1") || value=="1" && LobbyCapacity is not (>=1 and <=64)))
            throw new InvalidDataException("Lobby bot control or lobby size is unavailable.");
        if(action=="bots" && reason.StartsWith("fill:",StringComparison.Ordinal) && !BotFillSupported)throw new InvalidDataException("Total-player bot targets require the updated collector. Restart Splitgate after updating it.");
        if(action=="bots" && (reason.Length>0 && (!BotSettingsSupported || reason is not ("fill:lobby" or "balance:on" or "balance:off" or "fill:balance:on" or "fill:balance:off"))))throw new InvalidDataException("Native bot auto-balance is unavailable. Restart Splitgate after updating its collector.");
        if(action=="spectate" && Postgame)throw new InvalidDataException("Move players to Spectators before postgame.");
        if(action=="visibility" && value is not ("1" or "2"))throw new InvalidDataException("Choose Public or Private.");
        if(action=="team" && (!int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out int team) || !Teams.Any(t=>t.Id==team)))throw new InvalidDataException("Choose an available team.");
        if((action is "start" or "restart" or "end") && value.Length>0)throw new InvalidDataException("Unexpected host action value.");
        Text(Instance,512);Text(State,512,true);if(Code.Length>0)_=HostingAnnouncements.Code(Code);
        string body=string.Join('\n',["SGL-HOST-CONTROL-1",nonce,expires.ToString(CultureInfo.InvariantCulture),action,Instance,Code.Length>0?Code:"-",State.Length>0?State:"-",target.Length>0?target:"-",value.Length>0?value:"-",reason.Length>0?reason:"-"])+"\n";
        if(Encoding.UTF8.GetByteCount(body)>4096)throw new InvalidDataException("Host action request is too large.");
        return body;
    }
}

/// <summary>Explicit, expiring native actions on a channel separate from stats capture. Never automatically retries.</summary>
public sealed class HostingControlClient(string? output=null)
{
    readonly string directory=Path.GetFullPath(output??ScoreboardFileCapture.DefaultDirectory);
    static readonly SemaphoreSlim serial=new(1,1);
    public async Task<HostControlResult> Execute(StatisticsGameSession game,HostControlState snapshot,string action,string target="",string value="",string reason="",CancellationToken cancel=default)
    {
        if(!game.ExecutableSha256.Equals(StatisticsScoreboard.VerifiedGameBuild,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Host controls require the supported game build.");
        await serial.WaitAsync(cancel);
        string id=Guid.NewGuid().ToString("N"),input=Path.Combine(directory,"control-input-"+id+".txt"),response=Path.Combine(directory,"hostcontrol-"+id+".json"),temp=input+".tmp";
        try
        {
            string statusPath=Path.Combine(directory,"status.json");
            if(!File.Exists(statusPath) || File.GetLastWriteTimeUtc(statusPath)<game.StartedAt.UtcDateTime)throw new InvalidDataException("Restart Splitgate after the host-controls collector is installed.");
            var status=ScoreboardFileCapture.Read(statusPath);string runtime=(string?)status["runtimeSession"]??"";
            if((int?)status["hostControlProtocol"]!=1 || !System.Text.RegularExpressions.Regex.IsMatch(runtime,"\\A[A-Za-z0-9_-]{1,96}\\z"))throw new InvalidDataException("Host controls need the updated SGL collector. Close Splitgate to let SGL install it.");
            if(snapshot.RuntimeSession!=runtime)throw new InvalidDataException("The game runtime changed. Refresh the roster before trying again.");
            using var owned=new FileStream(Path.Combine(directory,".host-control.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            var started=DateTimeOffset.UtcNow;
            string body=snapshot.Command(id,started.ToUnixTimeSeconds()+10,action,target,value,reason);
            await File.WriteAllTextAsync(temp,body,new UTF8Encoding(false),cancel);File.Move(temp,input,true);
            string request=Path.Combine(directory,"control-request.txt"),requestTemp=request+"."+id+".tmp";
            try { await File.WriteAllTextAsync(requestTemp,"hostcontrol "+id+" "+runtime,new UTF8Encoding(false),cancel);File.Move(requestTemp,request,true); }
            finally {if(File.Exists(requestTemp))File.Delete(requestTemp);}
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);timeout.CancelAfter(TimeSpan.FromSeconds(6));
            try
            {
                while(!File.Exists(response))await Task.Delay(100,timeout.Token);
                var report=ScoreboardFileCapture.Read(response);
                if((int?)report["protocolVersion"]!=2 || (string?)report["command"]!="hostcontrol" || (string?)report["requestId"]!=id
                    || (string?)report["runtimeSession"]!=runtime || (bool?)report["success"]!=true
                    || !DateTimeOffset.TryParse((string?)report["capturedAt"],CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out var captured)
                    || captured<started.AddSeconds(-2) || captured>DateTimeOffset.UtcNow.AddSeconds(5))return new("unconfirmed","The game did not confirm this request. Refresh status before trying again.");
                var result=report["data"]!;string resultStatus=(string?)result["status"]??"";
                if((string?)result["profile"]!=HostControlState.Profile || resultStatus is not ("requested" or "verified" or "rejected"))return new("unconfirmed","The game returned an unsupported response. Refresh status before trying again.");
                return new(resultStatus,HostControlState.Text((string?)result["message"]??"",512)){RequestId=id};
            }
            catch(OperationCanceledException)when(!cancel.IsCancellationRequested)
            {return new("unconfirmed","No confirmation received. Refresh status before trying again; this action was not retried.");}
        }
        finally
        {
            try {foreach(string path in new[]{temp,input,response})if(File.Exists(path))File.Delete(path);}
            finally {serial.Release();}
        }
    }
}
