using SGL.Core;
static class HostingAutoKickChecks
{
    public static void Run(Action<bool,string> check)
    {
        var t=DateTimeOffset.UtcNow;
        var host=new HostPlayer("h","Host",0,false,true,false);
        HostPlayer P(string id)=>new(id,id,0,false,false,false){ConnectionId="IpConnection_"+id};
        HostControlState S(string phase="Primary",HostPlayer[]? rows=null,IReadOnlyDictionary<string,long>? kills=null)=>new("match","instance","match","ABC123",1,0,rows??[host,P("1"),P("2")],[],["kick"],"")
          {RuntimeSession="runtime",ModerationSupported=true,Experience="Experience.Name."+phase,FinalKills=kills};
        check(HostingAutoKickSettings.Read(null).Enabled,"Zero-kill rule is not on by default");
        check(!HostingAutoKickSettings.Read(new HostingAutoKickSettings(false).ToJson()).Enabled,"Explicit opt-out was not preserved");
        var kills=new Dictionary<string,long>{{"h",0},{"1",0},{"2",5}};
        HostingAutoKick Complete(int seconds=120,HostPlayer[]? rows=null,IReadOnlyDictionary<string,long>? final=null)
        {
            var e=new HostingAutoKick(new());e.Observe(S(),t);e.Observe(S(rows:rows),t.AddSeconds(seconds));
            e.Observe(S("PostGame",rows,final??kills),t.AddSeconds(seconds+1));e.Observe(S("PostGame",rows,final??kills),t.AddSeconds(seconds+4));return e;
        }
        var policy=Complete();var end=S("PostGame",kills:kills);
        check(policy.Next(end) is {PlayerId:"1",WireReason:"SGL-AUTO-ZERO"},"Verified 0-kill player was not selected");
        check(policy.Next(end)==null,"A kick was automatically retried");
        check(Complete(119).Next(end)==null,"A player under the 2-minute threshold was selected");
        check(Complete(final:new Dictionary<string,long>{{"h",0},{"2",5}}).Next(end)==null,"Missing kills counted as zero");
        check(Complete(rows:[host,P("1")with{IsSpectator=true},P("2")]).Next(end)==null,"Spectator was selected");
        check(Complete(rows:[host,P("1")with{IsBot=true},P("2")]).Next(end)==null,"Bot was selected");
        check(Complete(rows:[host,P("1")with{ConnectionId="IpConnection_9"},P("2")]).Next(end)==null,"A reconnect inherited old participation");
        policy=new(new());policy.Observe(S(rows:[host,P("2")]),t);policy.Observe(S(),t.AddSeconds(60));policy.Observe(S(),t.AddSeconds(120));
        policy.Observe(end,t.AddSeconds(121));policy.Observe(end,t.AddSeconds(124));check(policy.Next(end)==null,"Late joiner was selected");
        policy=new(new());policy.Observe(S(),t);policy.ConfirmActive(S(),t.AddSeconds(120));policy.Observe(end,t.AddSeconds(121));policy.Observe(end,t.AddSeconds(124));
        check(policy.Next(end)?.PlayerId=="1","Narrow verified phase observation failed to advance participation");
        policy=new(new());policy.Observe(S(),t);policy.Observe(S(),t.AddSeconds(30));policy.Observe(end,t.AddMinutes(4));policy.Observe(end,t.AddMinutes(4).AddSeconds(3));
        check(policy.Next(end)==null,"Delayed postgame polling made a short match eligible");
        policy=new(new());policy.Observe(S(),t);policy.Observe(S(),t.AddSeconds(150));policy.Suppress(S());policy.Observe(end,t.AddSeconds(151));
        check(policy.Next(end)==null&&!policy.HoldRotation(end),"Interrupted match triggered removal or stalled rotation");
        policy=new(new(false));policy.Observe(S(),t);policy.Observe(S(),t.AddSeconds(150));policy.Observe(end,t.AddSeconds(151));policy.Observe(end,t.AddSeconds(154));
        check(policy.Next(end)==null,"Disabled rule kicked a player");
    }
}
