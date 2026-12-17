using SGL.Core;

static class HostingJoinBalanceChecks
{
    public static void Run(Action<bool,string> check)
    {
        var now = DateTimeOffset.UtcNow;
        var tracker = new HostingJoinBalance();
        HostPlayer P(string id, int team) => new(id,id,team,false,id=="host",false);
        var host=P("host",0);
        var old=P("old",1);
        var guest=P("guest",0);
        var lobby = new HostControlState("lobby","instance","","ABC123",1,0,[host,old],
            [new(0,"Alpha",false),new(1,"Bravo",false),new(255,"Spectators",true)],["team"],"")
            { RuntimeSession="runtime", IsFreeForAll=false, JoinBalanceSupported=true };
        JoinTeamMove? Read(HostControlState state, bool humans=true)
        {
            tracker.Observe(state,now);
            return tracker.Take(state,humans);
        }
        check(Read(lobby)==null,"Existing roster moved");
        var manual=lobby with {Players=[host,old with {TeamId=0}]};
        check(Read(manual)==null,"Host assignment was undone");
        var joined=manual with {Players=[..manual.Players,guest]};
        var move=Read(joined);
        check(move is {Player.Id:"guest",Destination:1,Guard:"SGL-JOIN:0:lobby:H"},"New player did not fill smaller team");
        check(Read(joined)==null,"Unconfirmed team move retried");
        var same=joined with {Players=[host,guest,old with {TeamId=0}]};
        check(Read(same)==null,"Roster reorder caused another move");
        var spec=P("viewer",255) with {IsSpectator=true};
        check(Read(same with {Players=[..same.Players,spec]})==null,"Spectator assigned to play");
        check(Read(same with {Players=[..same.Players,P("viewer",0)]})==null,"Spectator return treated as a join");
        foreach (var skip in new[]{manual with {IsFreeForAll=true}, manual with {IsFreeForAll=null},
            manual with {JoinBalanceSupported=false},manual with {Actions=[]},manual with {Players=[old]}})
        {
            tracker.Reset();
            Read(skip);
            check(Read(skip with {Players=[..skip.Players,guest]})==null,"Unverified or FFA roster moved");
        }
        tracker.Reset();
        Read(manual);
        check(Read(joined with {Code="XYZ123"})==null,"New lobby moved old players");
        tracker.Reset();
        Read(lobby);
        check(Read(lobby with {Players=[host,old,guest]})==null,"Odd but even-as-possible teams disturbed");
        var multi=manual with {Teams=[..manual.Teams,new(2,"Charlie",false)],Players=[..manual.Players,P("b",1)]};
        Read(multi);
        check(Read(multi with {Players=[..multi.Players,guest]})?.Destination==2,"Did not choose the smallest of three teams");
        tracker.Reset();
        Read(manual);
        var two=manual with {Players=[..manual.Players,guest,P("second",0)]};
        check(Read(two)?.Player.Id=="guest","First joined player missed");
        check(Read(two with {Players=[..manual.Players,guest with {TeamId=1},P("second",0)]})?.Player.Id=="second","Second joined player missed");
        var match=manual with {Phase="match",State="match",Experience="Experience.Name.Primary"};
        check(Read(match)==null,"Match startup moved existing players");
        var connected=guest with {ConnectionId="IpConnection_123"};
        var active=match with {Players=[..match.Players,connected,P("bot",1) with {IsBot=true}]};
        check(Read(active)?.Guard=="SGL-JOIN:0:IpConnection_123:H","Active match connection missing");
        check(Read(active with {Players=[..match.Players,connected with {Id="respawn"}]})==null,"Respawn counted as a join");
        tracker.Reset();
        Read(match);
        check(Read(active with {Players=[..match.Players,guest]})==null,"Unverified connection was moved");
        check(Read(active)?.Player.Id=="guest","Late connection identity did not resolve");
        tracker.Reset();
        Read(match);
        var unassigned=active with {Teams=[new(0,"Alpha",false),new(1,"Bravo",false),new(255,"Unassigned",false)],
            Players=[..match.Players,connected with {TeamId=255}]};
        check(Read(unassigned)==null && Read(active)?.Destination==1,"Unassigned team blocked the actual join or became a destination");
        tracker.Reset();
        Read(match);
        var fixedBots=active with {Players=[..active.Players,P("bot2",1) with {IsBot=true}]};
        check(Read(fixedBots,false)==null,"Ignored fixed bots");
        tracker.Reset();
        Read(manual);
        tracker.Observe(joined,now);
        tracker.Preserve(guest);
        check(Read(joined)==null,"A manual player move was overwritten");
    }
}
