using SGL.Core;

static class HostingTeamShuffleChecks
{
    public static void Run(Action<bool,string> check)
    {
        HostControlState State(int humans,int teams)=>new("lobby","instance","","ABC123",1,null,
            Enumerable.Range(0,humans).Select(i=>new HostPlayer("p"+i,"Player "+i,0,false,i==0,false))
                .Concat([new("spectator","Spectator",255,false,false,true),new("bot","Bot",0,true,false,false)]).ToArray(),
            Enumerable.Range(0,teams).Select(i=>new HostTeam(i,"Team "+i,false)).Append(new(255,"Spectators",true)).ToArray(),["start","team"],"")
            {RuntimeSession="runtime",IsFreeForAll=false,TeamShuffleSupported=true};
        var rng=new Random(1729);
        for(int teams=2;teams<=6;teams++)for(int humans=2;humans<=24;humans++)for(int draw=0;draw<8;draw++)
        {
            var state=State(humans,teams);var plan=new HostingTeamShuffle(state,rng.Next);
            var sizes=state.Teams.Where(t=>!t.IsSpectator).Select(t=>plan.Assignments.Count(p=>p.TeamId==t.Id)).ToArray();
            check(sizes.Max()-sizes.Min()<=1,"Shuffle created uneven human teams");
            check(plan.Assignments.Length==humans&&plan.Assignments.Select(p=>p.PlayerId).Distinct().Count()==humans,"Shuffle lost or duplicated active players");
            check(plan.Assignments.All(p=>p.PlayerId!="bot"&&p.PlayerId!="spectator"),"Shuffle moved a bot or spectator");
            var moved=state with{Players=state.Players.Select(p=>plan.Assignments.FirstOrDefault(a=>a.PlayerId==p.Id) is {} a?p with{TeamId=a.TeamId}:p).ToArray()};
            check(plan.Verified(moved),"Completed shuffle was not verified");
        }
        var origin=State(6,3);var shuffle=new HostingTeamShuffle(origin,rng.Next);
        bool Reject(HostControlState state){try{shuffle.Validate(state);return false;}catch(InvalidOperationException){return true;}}
        check(Reject(origin with{Phase="match"})&&Reject(origin with{Code="OTHER1"})&&Reject(origin with{RuntimeSession="other"}),"Shuffle crossed a match or lobby change");
        check(Reject(origin with{Players=origin.Players.Skip(1).ToArray()})&&Reject(origin with{Players=origin.Players.Append(new("new","New",0,false,false,false)).ToArray()}),"Shuffle accepted a changed roster");
        check(Reject(origin with{Players=origin.Players.Select(p=>p.Id=="p1"?p with{IsSpectator=true}:p).ToArray()}),"Shuffle pulled a newly spectating player back into play");
        check(Reject(origin with{Teams=origin.Teams.Skip(1).ToArray()}),"Shuffle accepted a changed team layout");
        check(new HostingTeamShuffle(origin with{IsFreeForAll=true},rng.Next).Skipped,"FFA was shuffled");
        check(new HostingTeamShuffle(State(1,2),rng.Next).Skipped,"Solo lobby was shuffled");
        bool unknown=false;try{_=new HostingTeamShuffle(origin with{IsFreeForAll=null},rng.Next);}catch(InvalidOperationException){unknown=true;}
        check(unknown,"Unknown team layout was guessed");
        bool old=false;try{_=new HostingTeamShuffle(origin with{TeamShuffleSupported=false},rng.Next);}catch(InvalidOperationException){old=true;}
        check(old,"Old collector was allowed to shuffle without spectator dispatch protection");
        var wire=origin.Command(new('a',32),DateTimeOffset.UtcNow.ToUnixTimeSeconds()+10,"team","p1","1","SGL-SHUFFLE");
        check(wire.Contains("SGL-SHUFFLE\n"),"Shuffle dispatch guard was lost");
        foreach(var (state,player) in new[]{(origin with{TeamShuffleSupported=false},"p1"),(origin,"spectator"),(origin,"bot"),(origin with{Phase="match"},"p1")})
        {
            bool rejected=false;try{state.Command(new('a',32),1,"team",player,"1","SGL-SHUFFLE");}catch(InvalidDataException){rejected=true;}
            check(rejected,"Invalid shuffle target/context passed command validation");
        }
        var json=new System.Text.Json.Nodes.JsonObject{
            ["profile"]=HostControlState.Profile,["host"]=true,["phase"]="lobby",["instance"]="instance",["state"]="",["code"]="ABC123",
            ["players"]=new System.Text.Json.Nodes.JsonArray(),["teams"]=new System.Text.Json.Nodes.JsonArray(),["actions"]=new System.Text.Json.Nodes.JsonArray(),["teamShuffleProtocol"]=1};
        check(HostControlState.Parse(json).TeamShuffleSupported,"Native shuffle capability was not parsed");
        json.Remove("teamShuffleProtocol");check(!HostControlState.Parse(json).TeamShuffleSupported,"Old collector was mistaken for shuffle-capable");
    }
}
