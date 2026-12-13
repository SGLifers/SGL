using SGL.Core;

static class HostingAutoKickChecks
{
    public static void Run(Action<bool,string> check)
    {
        var time=DateTimeOffset.UtcNow;
        var host=new HostPlayer("h","Host",0,false,true,false);
        HostPlayer Player(string id,long token=1,int idle=0)=>new(id,id,0,false,false,false){ConnectionId="IpConnection_"+id,Activity=new(idle,token)};
        HostControlState State(string phase="Experience.Name.Primary",HostPlayer[]? players=null,IReadOnlyDictionary<string,long>? xp=null)=>new("match","instance","match","ABC123",1,0,players??[host,Player("1"),Player("2")],[],["kick"],"")
            {RuntimeSession="runtime",Experience=phase,ModerationSupported=true,FinalXp=xp};
        var defaults=HostingAutoKickSettings.Read(null);check(!defaults.IdleEnabled&&!defaults.XpEnabled,"Automatic kicks were enabled by default");
        var off=new HostingAutoKick(defaults);off.Observe(State(players:[host,Player("1",idle:999)]),time);check(off.Next(State())==null,"Disabled policy issued a kick");
        var idle=new HostingAutoKick(new(true,30));var inactive=State(players:[host,Player("1",idle:100)]);
        idle.Observe(inactive,time);check(idle.Next(inactive)==null,"Inactivity rule lacked an activation grace period");
        idle.Observe(inactive,time.AddSeconds(30));var kick=idle.Next(inactive);
        check(kick?.PlayerId=="1"&&kick.WireReason=="SGL-AUTO-AFK:30:1","Idle threshold did not bind a fresh native activity token");
        check(idle.Next(inactive)==null,"Uncertain AFK kick would be retried");
        var exempt=inactive with {Players=[host with {Activity=new(999,1)},Player("2",idle:999) with {IsBot=true},Player("3",idle:999) with {IsSpectator=true}]};
        idle.Observe(exempt,time.AddSeconds(60));check(idle.Next(exempt)==null,"Host/bot/spectator was targeted");
        var policy=new HostingAutoKickSettings(false,180,true,50,1);
        HostingAutoKick Complete(Dictionary<string,long> xp,bool pregame=true,HostPlayer[]? finalPlayers=null)
        {
            var engine=new HostingAutoKick(policy);
            if(pregame)engine.Observe(State("Experience.Name.PreGame"),time);
            engine.Observe(State(),time.AddSeconds(30));
            engine.Observe(State("Experience.Name.PostGame",finalPlayers,xp),time.AddSeconds(90));engine.Observe(State("Experience.Name.PostGame",finalPlayers,xp),time.AddSeconds(93));return engine;
        }
        var scores=new Dictionary<string,long>{{"h",100},{"1",25},{"2",100}};
        var final=State("Experience.Name.PostGame",xp:scores);var engine=Complete(scores);
        check(engine.Next(final)?.PlayerId=="1","Single completed match XP comparison did not choose the lowest eligible human");
        check(engine.Next(final)==null,"XP kick cap/replay protection was lost");
        engine.Observe(State("lobby") with {Phase="lobby",State="",Actions=["start","select"]},time.AddSeconds(100));
        engine.Observe(State("Experience.Name.PreGame"),time.AddSeconds(110));engine.Observe(State(),time.AddSeconds(140));engine.Observe(final,time.AddSeconds(200));engine.Observe(final,time.AddSeconds(203));
        check(engine.Next(final)?.PlayerId=="1","Reused world names prevented applying the XP rule to a new match");
        var reconnected=Complete(scores);check(reconnected.Next(final with {Players=[host,Player("1") with {ConnectionId="IpConnection_99"},Player("2")]})==null,"A new connection inherited an old XP kick");
        foreach(long amount in new long[]{50,51})
        {
            var boundary=new Dictionary<string,long>(scores){["1"]=amount};
            check((Complete(boundary).Next(State("Experience.Name.PostGame",xp:boundary))!=null)==(amount==50),"XP percentage boundary did not use the other humans' average exactly");
        }
        check(Complete(scores,false).Next(final)==null,"Starting SGL mid-match punished a partial participant");
        var zero=new Dictionary<string,long>{{"h",0},{"1",0},{"2",0}};
        check(Complete(zero).Next(State("Experience.Name.PostGame",xp:zero))==null,"Zero average caused performance kicks");
        var incomplete=new Dictionary<string,long>{{"h",100},{"1",0}};
        check(Complete(incomplete).Next(State("Experience.Name.PostGame",xp:incomplete))==null,"Missing XP became zero");
        var joined=new[]{host,Player("1"),Player("2"),Player("3")};var scoresLate=new Dictionary<string,long>(scores){{"3",0}};
        var late=Complete(scoresLate,finalPlayers:joined);check(late.Next(State("Experience.Name.PostGame",joined,scoresLate))?.PlayerId=="1","Late join changed full-match comparison");
        check(late.Next(State("Experience.Name.PostGame",joined,scoresLate))==null,"Late joiner was kicked for low XP");
        var interrupted=new HostingAutoKick(policy);interrupted.Observe(State("Experience.Name.PreGame"),time);interrupted.Observe(State(),time.AddSeconds(30));interrupted.Suppress(State());interrupted.Observe(final,time.AddSeconds(90));
        check(interrupted.Next(final)==null,"Forced end/restart triggered a performance penalty");
        var missing=new HostingAutoKick(policy);missing.Observe(State("Experience.Name.PreGame"),time);missing.Observe(State(),time.AddSeconds(30));var noXp=State("Experience.Name.PostGame");missing.Observe(noXp,time.AddSeconds(90));
        check(missing.HoldRotation(noXp),"Rotation discarded a pending final XP read");missing.Observe(noXp,time.AddSeconds(106));check(!missing.HoldRotation(noXp),"Missing XP blocked rotation indefinitely");
    }
}
