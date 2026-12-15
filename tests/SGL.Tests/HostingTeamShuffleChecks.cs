using SGL.Core;

static class HostingTeamShuffleChecks
{
    public static void Run(Action<bool,string> check)
    {
        HostControlState State(int humans,int teams)=>new("lobby","instance","","ABC123",1,null,
            Enumerable.Range(0,humans).Select(i=>new HostPlayer("p"+i,"Player "+i,0,false,i==0,false))
                .Concat([new("spectator","Spectator",255,false,false,true),new("bot","Bot",0,true,false,false)]).ToArray(),
            Enumerable.Range(0,teams).Select(i=>new HostTeam(i,"Team "+i,false)).Append(new(255,"Spectators",true)).ToArray(),["start","team","shuffle"],"")
            {RuntimeSession="runtime",IsFreeForAll=false,TeamShuffleSupported=true};
        for(int teams=2;teams<=6;teams++)for(int humans=2;humans<=24;humans++)
        {
            var state=State(humans,teams);var plan=new HostingTeamShuffle(state);
            var moved=state with{Players=state.Players.Select((p,i)=>!p.IsSpectator&&!p.IsBot?p with{TeamId=i%teams}:p).ToArray()};
            check(plan.Verified(moved),"Native balanced shuffle was not verified");
            check(!plan.Verified(state),"Unbalanced teams were accepted before native shuffle settled");
        }
        var origin=State(6,3);var shuffle=new HostingTeamShuffle(origin);
        bool Reject(HostControlState state){try{shuffle.Validate(state);return false;}catch(InvalidOperationException){return true;}}
        check(Reject(origin with{Phase="match"})&&Reject(origin with{Code="OTHER1"})&&Reject(origin with{RuntimeSession="other"}),"Shuffle crossed a match or lobby change");
        check(Reject(origin with{Players=origin.Players.Skip(1).ToArray()})&&Reject(origin with{Players=origin.Players.Append(new("new","New",0,false,false,false)).ToArray()}),"Shuffle accepted a changed roster");
        check(Reject(origin with{Players=origin.Players.Select(p=>p.Id=="p1"?p with{IsSpectator=true}:p).ToArray()}),"Shuffle pulled a newly spectating player back into play");
        check(Reject(origin with{Teams=origin.Teams.Skip(1).ToArray()}),"Shuffle accepted a changed team layout");
        check(new HostingTeamShuffle(origin with{IsFreeForAll=true}).Skipped,"FFA was shuffled");
        check(new HostingTeamShuffle(State(1,2)).Skipped,"Solo lobby was shuffled");
        bool unknown=false;try{_=new HostingTeamShuffle(origin with{IsFreeForAll=null});}catch(InvalidOperationException){unknown=true;}
        check(unknown,"Unknown team layout was guessed");
        bool old=false;try{_=new HostingTeamShuffle(origin with{TeamShuffleSupported=false});}catch(InvalidOperationException){old=true;}
        check(old,"Old collector was allowed to shuffle without spectator dispatch protection");
        var wire=origin.Command(new('a',32),DateTimeOffset.UtcNow.ToUnixTimeSeconds()+10,"shuffle");
        check(wire.Contains("\nshuffle\n"),"Shuffle dispatch guard was lost");
        foreach(var (state,player) in new[]{(origin with{TeamShuffleSupported=false},"p1"),(origin,"spectator"),(origin,"bot"),(origin with{Phase="match"},"p1")})
        {
            bool rejected=false;try{state.Command(new('a',32),1,"team",player,"1","SGL-SHUFFLE");}catch(InvalidDataException){rejected=true;}
            check(rejected,"Invalid shuffle target/context passed command validation");
        }
        var json=new System.Text.Json.Nodes.JsonObject{
            ["profile"]=HostControlState.Profile,["host"]=true,["phase"]="lobby",["instance"]="instance",["state"]="",["code"]="ABC123",
            ["players"]=new System.Text.Json.Nodes.JsonArray(),["teams"]=new System.Text.Json.Nodes.JsonArray(),["actions"]=new System.Text.Json.Nodes.JsonArray(),["teamShuffleProtocol"]=2};
        check(HostControlState.Parse(json).TeamShuffleSupported,"Native shuffle capability was not parsed");
        json["teamShuffleProtocol"]=1;check(!HostControlState.Parse(json).TeamShuffleSupported,"Rejected per-player shuffle protocol was accepted");
        json.Remove("teamShuffleProtocol");check(!HostControlState.Parse(json).TeamShuffleSupported,"Old collector was mistaken for shuffle-capable");
    }
}
