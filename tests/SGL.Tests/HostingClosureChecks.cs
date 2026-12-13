using System.Text.Json.Nodes;
using SGL.Core;

static class HostingClosureChecks
{
    public static void Run(Action<bool,string> check)
    {
        var now=DateTimeOffset.UtcNow;string id=new('a',32);
        HostingMembership M(string state="member",string code="ABC123",string runtime="runtime",string instance="instance",string? nonce=null,int age=0)=>
            new(state,code,instance){RuntimeSession=runtime,ObservationId=nonce??Guid.NewGuid().ToString("N"),CapturedAt=now.AddSeconds(-age)};
        var policy=new HostingLobbyClosure();
        check(policy.Observe(id,"ABC123",M("host"),now)==null && !policy.Pending,"Native ownership falsely closed a lobby");
        var sample=M();policy.Observe(id,"ABC123",sample,now);now=now.AddSeconds(10);
        check(policy.Observe(id,"ABC123",sample with {CapturedAt=now},now)==null,"Reusing an observation confirmed ownership loss");
        check(policy.Observe(id,"ABC123",M(),now)?.AnnouncementId==id,"Fresh confirmed ownership loss did not close the exact announcement");
        check(policy.Observe(id,"ABC123",null,now)!=null,"Confirmed close was lost during a network retry");
        id=new('b',32);check(policy.Observe(id,"ABC123",null,now)==null && !policy.Pending,"Closure crossed into a new announcement");
        foreach(string state in new[]{"none","other","exited","member"})
        {
            policy=new();policy.Observe(id,"ABC123",M(state),now);now=now.AddSeconds(7);
            check(policy.Observe(id,"ABC123",M(state),now)!=null,"Verified departure was not closed: "+state);
        }
        policy=new();policy.Observe(id,"ABC123",M("host","NEW123"),now);now=now.AddSeconds(7);
        check(policy.Observe(id,"ABC123",M("host","NEW123"),now)?.Code=="ABC123","A different native lobby retargeted the announcement");
        foreach(string reset in new[]{"unknown","stale","runtime","instance","gap","host"})
        {
            policy=new();policy.Observe(id,"ABC123",M(),now);now=now.AddSeconds(reset=="gap"?31:7);
            var value=reset switch {"unknown"=>null,"stale"=>M(age:20),"runtime"=>M(runtime:"new"),"instance"=>M(instance:"new"),"host"=>M("host"),_=>M()};
            check(policy.Observe(id,"ABC123",value,now)==null,"Unsafe departure confirmation after "+reset);
        }
        var json=new JsonObject{["status"]="unavailable",["gameInstance"]="instance",["membership"]=new JsonObject{
            ["source"]="local_player_lobby_membership",["gameInstance"]="instance",["state"]="member",["code"]="abc123"}};
        check(HostingGameReader.Parse(json).Membership is {State:"member",Code:"ABC123"},"Non-authoritative membership proof was discarded");
        json["membership"]!["gameInstance"]="old";
        check(HostingGameReader.Parse(json).Membership==null,"Stale native membership was accepted");
        json["membership"]!["gameInstance"]="instance";json["membership"]!["code"]="invalid";
        check(HostingGameReader.Parse(json).Membership==null,"Invalid membership identity was accepted");
    }
}
