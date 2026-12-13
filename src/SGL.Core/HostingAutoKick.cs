using System.Text.Json.Nodes;

namespace SGL.Core;

public sealed record HostingAutoKickSettings(bool IdleEnabled=false,int IdleSeconds=180,bool XpEnabled=false,int PercentBelowAverage=50,int MaxXpKicks=1)
{
    public void Validate()
    {
        if(IdleSeconds is <30 or >3600 || PercentBelowAverage is <1 or >100 || MaxXpKicks is <1 or >64)
            throw new InvalidDataException("Inactivity must be 30–3600 seconds, XP margin 1–100%, and maximum XP kicks 1–64.");
    }
    public JsonObject ToJson()=>new(){["idleEnabled"]=IdleEnabled,["idleSeconds"]=IdleSeconds,["xpEnabled"]=XpEnabled,["percentBelowAverage"]=PercentBelowAverage,["maxXpKicks"]=MaxXpKicks};
    public static HostingAutoKickSettings Read(JsonNode? node)
    {
        if(node==null)return new();
        try
        {
            var settings=new HostingAutoKickSettings((bool)node["idleEnabled"]!,(int)node["idleSeconds"]!,(bool)node["xpEnabled"]!,(int)node["percentBelowAverage"]!,(int)node["maxXpKicks"]!);
            settings.Validate();return settings;
        }
        catch(Exception e)when(e is InvalidOperationException or FormatException or NullReferenceException or ArgumentException)
        {throw new InvalidDataException("Saved automatic-kick settings are invalid; both rules are disabled.",e);}
    }
}

public sealed record HostAutoKickDecision(string PlayerId,string ConnectionId,string WireReason,string Description);

/// <summary>One-match, fixed-baseline decisions; no transport, native calls or name-based identity.</summary>
public sealed class HostingAutoKick
{
    readonly HostingAutoKickSettings settings;
    string match="";
    bool pregame,started,evaluated,suppressed;
    DateTimeOffset? postgameAt;
    DateTimeOffset? idleSince;
    DateTimeOffset? xpStableAt;
    string xpSignature="";
    DateTimeOffset observedAt;
    readonly HashSet<string> cohort=new(StringComparer.Ordinal),attempts=new(StringComparer.Ordinal);
    readonly Queue<HostAutoKickDecision> pending=new();
    public string Status { get; private set; }="Automatic kicks are off.";
    public HostingAutoKick(HostingAutoKickSettings settings){settings.Validate();this.settings=settings;}
    static string Key(HostPlayer p)=>p.Id+"\n"+p.ConnectionId;
    static bool Human(HostPlayer p)=>!p.IsBot && !p.IsSpectator;
    static string Context(HostControlState s)=>s.RuntimeSession+"\n"+s.Instance+"\n"+s.Code+"\n"+s.State;
    public void Suppress(HostControlState state){if(Context(state)==match){suppressed=true;pending.Clear();evaluated=true;Status="XP rule skipped for an interrupted match.";}}
    public void Observe(HostControlState state,DateTimeOffset now)
    {
        observedAt=now;
        if(!settings.IdleEnabled && !settings.XpEnabled){Status="Automatic kicks are off.";return;}
        if(!state.ModerationSupported){Status="Waiting for the updated collector and a hosted match.";return;}
        if(state.Phase=="lobby" && state.Allows("start") && state.Allows("select")){match="";pending.Clear();return;}
        if(state.Phase!="match")return;
        string next=Context(state);
        if(match!=next || state.Experience=="Experience.Name.PreGame" && started){match=next;pregame=started=evaluated=suppressed=false;postgameAt=idleSince=xpStableAt=null;xpSignature="";cohort.Clear();attempts.Clear();pending.Clear();}
        if(state.Experience=="Experience.Name.PreGame"){pregame=true;return;}
        if(state.Experience=="Experience.Name.Primary")
        {
            idleSince??=now;
            if(!started){started=true;if(pregame)foreach(var p in state.Players.Where(Human))cohort.Add(Key(p));}
            cohort.IntersectWith(state.Players.Where(Human).Select(Key));
            Status=settings.XpEnabled && !pregame?"XP rule waits for the next full match; inactivity rule uses live observations.":"Monitoring enabled rules.";
            return;
        }
        if(!state.Postgame || !settings.XpEnabled || evaluated || suppressed)return;
        postgameAt??=now;
        if(!pregame || !started){evaluated=true;Status="XP rule skipped: the full match was not observed.";return;}
        if(now-postgameAt>TimeSpan.FromSeconds(15)){evaluated=true;Status="XP rule skipped: final XP did not settle in time.";return;}
        if(state.FinalXp==null)
        {
            xpStableAt=null;xpSignature="";Status="Waiting for the final XP scoreboard.";
            return;
        }
        string signature=string.Join("|",state.FinalXp.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>p.Key+"="+p.Value));
        if(signature!=xpSignature){xpSignature=signature;xpStableAt=now;Status="Waiting for final XP to settle.";return;}
        if(xpStableAt==null || now-xpStableAt<TimeSpan.FromSeconds(2))return;
        var humans=state.Players.Where(p=>Human(p)&&cohort.Contains(Key(p))).ToArray();
        if(humans.Length<2 || humans.Any(p=>!state.FinalXp.ContainsKey(p.Id)))
        {evaluated=true;Status="XP rule skipped: insufficient complete human-player results.";return;}
        evaluated=true;
        long total=humans.Sum(p=>state.FinalXp[p.Id]);int others=humans.Length-1;
        foreach(var p in humans.Where(p=>!p.IsHost && p.ConnectionId.Length>0).OrderBy(p=>state.FinalXp[p.Id]).ThenBy(p=>p.Id,StringComparer.Ordinal))
        {
            long xp=state.FinalXp[p.Id],peerTotal=total-xp;
            if(peerTotal<=0 || xp*others*100>peerTotal*(100-settings.PercentBelowAverage))continue;
            pending.Enqueue(new(p.Id,p.ConnectionId,"SGL-AUTO-XP:"+xp,
                $"{p.Name}: {xp:N0} XP; other full-match humans averaged {(double)peerTotal/others:N0} XP (at least {settings.PercentBelowAverage}% below)."));
            if(pending.Count>=settings.MaxXpKicks)break;
        }
        Status=pending.Count>0?$"{pending.Count} player(s) meet the XP rule.":"No player meets the XP rule.";
    }
    public bool HoldRotation(HostControlState state)=>state.ModerationSupported && Context(state)==match && state.Postgame && settings.XpEnabled && (!evaluated && pregame && started || pending.Count>0 && state.Allows("kick"));
    public HostAutoKickDecision? Next(HostControlState state)
    {
        if(!state.ModerationSupported || state.Phase!="match" || state.Code.Length==0 || state.RuntimeSession.Length==0 || Context(state)!=match || !state.Allows("kick"))return null;
        if(state.Postgame)
        {
            while(pending.TryDequeue(out var candidate))
                if(state.Players.Any(p=>p.Id==candidate.PlayerId && p.ConnectionId==candidate.ConnectionId && Human(p)&&!p.IsHost))return candidate;
            return null;
        }
        if(!settings.IdleEnabled || state.Experience!="Experience.Name.Primary" || idleSince==null || observedAt-idleSince<TimeSpan.FromSeconds(settings.IdleSeconds))return null;
        foreach(var p in state.Players.Where(p=>Human(p)&&!p.IsHost&&p.ConnectionId.Length>0))
        {
            if(p.Activity is not {} activity || activity.IdleSeconds<settings.IdleSeconds)continue;
            string key=Key(p)+"\n"+activity.Token;
            if(attempts.Count>=512 || !attempts.Add(key))continue;
            return new(p.Id,p.ConnectionId,$"SGL-AUTO-AFK:{settings.IdleSeconds}:{activity.Token}",$"{p.Name}: no observed movement, aim or firing for {activity.IdleSeconds} seconds.");
        }
        return null;
    }
}
