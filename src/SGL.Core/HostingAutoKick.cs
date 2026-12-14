using System.Text.Json.Nodes;
namespace SGL.Core;

public sealed record HostingAutoKickSettings(bool Enabled=true)
{
    public void Validate() { }
    public JsonObject ToJson()=>new(){["version"]=2,["enabled"]=Enabled};
    public static HostingAutoKickSettings Read(JsonNode? node)
    {
        // The old AFK/XP rules are retired. Explicit version-2 opt-outs persist.
        if(node==null)return new();
        if(node is JsonObject o)
        {
            if(o["version"] is JsonValue n && n.TryGetValue<int>(out int version) && version==2)
                return o["enabled"] is JsonValue v && v.TryGetValue<bool>(out bool enabled)?new(enabled):new(false);
            if(o.ContainsKey("idleEnabled") || o.ContainsKey("xpEnabled"))return new();
        }
        return new(false);
    }
}
public sealed record HostAutoKickDecision(string PlayerId,string ConnectionId,string WireReason,string Description);

/// <summary>Conservative observed participation: missing results never count as zero.</summary>
public sealed class HostingAutoKick(HostingAutoKickSettings settings)
{
    string match="",signature="";
    bool evaluated,suppressed;
    DateTimeOffset lastActive,ended,stable;
    readonly Dictionary<string,DateTimeOffset> joined=new(StringComparer.Ordinal);
    readonly Queue<HostAutoKickDecision> pending=new();
    public string Status {get;private set;}="Waiting for the next hosted match.";
    static string Key(HostPlayer p)=>p.Id+"\n"+p.ConnectionId;
    static bool Human(HostPlayer p)=>!p.IsBot&&!p.IsSpectator;
    static string Context(HostControlState s)=>s.RuntimeSession+"\n"+s.Instance+"\n"+s.Code+"\n"+s.State;
    public void Suppress(HostControlState s){if(Context(s)==match){suppressed=evaluated=true;pending.Clear();Status="Automatic kicks skipped for the interrupted match.";}}
    public void ConfirmActive(HostControlState s,DateTimeOffset now)
    {
        if(Context(s)==match && s.Experience=="Experience.Name.Primary" && now>=lastActive)lastActive=now;
    }
    public void Observe(HostControlState s,DateTimeOffset now)
    {
        if(!settings.Enabled){Status="Automatic kicks are off.";return;}
        if(!s.ModerationSupported){Status="Waiting for a supported hosted match.";return;}
        if(s.Phase=="lobby"){match="";joined.Clear();pending.Clear();return;}
        if(s.Phase!="match")return;
        if(Context(s)!=match || s.Experience=="Experience.Name.PreGame" && ended!=default)
        {match=Context(s);joined.Clear();pending.Clear();signature="";lastActive=ended=stable=default;evaluated=suppressed=false;}
        if(s.Experience is "Experience.Name.PreGame" or "Experience.Name.Primary")
        {
            var present=s.Players.Where(Human).Select(Key).ToHashSet(StringComparer.Ordinal);
            foreach(string old in joined.Keys.Where(k=>!present.Contains(k)).ToArray())joined.Remove(old);
            foreach(var p in s.Players.Where(Human))joined.TryAdd(Key(p),now);
            if(s.Experience=="Experience.Name.Primary")ConfirmActive(s,now);
            Status="After matches: kick players with 0 kills who were present for at least 2 minutes. Host, bots and spectators are exempt.";
            return;
        }
        if(!s.Postgame || evaluated || suppressed)return;
        if(ended==default)ended=now;
        if(now-ended>TimeSpan.FromSeconds(15)){evaluated=true;Status="Automatic kicks skipped: final kills unavailable.";return;}
        if(s.FinalKills==null){signature="";Status="Waiting for verified final kills.";return;}
        string next=string.Join("|",s.FinalKills.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Key+"="+x.Value));
        if(next!=signature){signature=next;stable=now;return;}
        if(now-stable<TimeSpan.FromSeconds(2))return;
        evaluated=true;
        foreach(var p in s.Players.Where(p=>Human(p)&&!p.IsHost&&p.ConnectionId.Length>0))
            // Last confirmed active time is a lower bound on match end, so a
            // delayed postgame read cannot make a late joiner eligible.
            if(joined.TryGetValue(Key(p),out var since) && lastActive-since>=TimeSpan.FromMinutes(2)
                && s.FinalKills.TryGetValue(p.Id,out long kills)&&kills==0)
                pending.Enqueue(new(p.Id,p.ConnectionId,"SGL-AUTO-ZERO",p.Name+": 0 kills; present for at least 2 minutes before match end."));
        Status=pending.Count>0?$"{pending.Count} player(s) meet the zero-kill rule.":"No player meets the zero-kill rule.";
    }
    public bool HoldRotation(HostControlState s)=>settings.Enabled && s.ModerationSupported && Context(s)==match && s.Postgame && (!evaluated&&!suppressed||pending.Count>0&&s.Allows("kick"));
    public HostAutoKickDecision? Next(HostControlState s)
    {
        if(!settings.Enabled||!s.ModerationSupported||!s.Postgame||Context(s)!=match||!s.Allows("kick"))return null;
        while(pending.TryDequeue(out var p))
            if(s.Players.Any(r=>r.Id==p.PlayerId&&r.ConnectionId==p.ConnectionId&&Human(r)&&!r.IsHost))return p;
        return null;
    }
}
