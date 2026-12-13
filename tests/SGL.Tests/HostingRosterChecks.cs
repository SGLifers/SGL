using SGL.Core;

static class HostingRosterChecks
{
    public static void Run(Action<bool,string> check)
    {
        var state=new HostControlState("match","instance","state","ABC123",1,0,
            [new("a","Alice",4,false,false,false),new("b","Bob",8,false,false,false),new("s","Spectator",254,false,false,true)],
            [new(4,"Red",false),new(8,"Blue",false),new(17,"Green",false),new(254,"Spectators",true)],[],""){IsFreeForAll=false};
        var groups=HostingRoster.Sections(state);
        check(groups.Length==4 && groups[0].Name=="Red" && groups[2].Name=="Green" && groups[2].Players.Length==0,"Empty native teams or a multi-team identity were lost");
        check(groups[^1].IsSpectator && groups[^1].Players.Single().Id=="s","Spectators were assigned to an active team");
        groups=HostingRoster.Sections(state with {IsFreeForAll=true});
        check(groups.Length==2 && groups[0].Name=="Game" && groups[0].Players.Length==2 && groups[1].IsSpectator,"FFA did not have exactly Game and Spectators tables");
        groups=HostingRoster.Sections(state with {Teams=Enumerable.Range(0,24).Select(i=>new HostTeam(i,"Squad "+i,false)).ToArray()});
        check(groups.Length==25,"Arena Royale squads were collapsed into a two-team or FFA layout");
        check(HostingRoster.Sections(HostControlState.Unavailable()).Length==0,"Unavailable data fabricated teams");
        check(HostingRoster.Sections(state with {Players=[]})[^1].Name=="Spectators","An empty Spectators table disappeared");
        var capable=state with {Players=[state.Players[0] with {CanSpectate=true,ConnectionId="IpConnection_123"}],Actions=["spectate"]};
        string wire=capable.Command(new string('a',32),1,"spectate","a");
        check(wire.Contains("\na\nIpConnection_123\n"),"Spectator request was not bound to the exact player connection");
        bool rejected=false;try{capable.Command(new string('a',32),1,"spectate","a","IpConnection_999");}catch(InvalidDataException){rejected=true;}
        check(rejected,"Spectator transition accepted another player's connection");
    }
}
