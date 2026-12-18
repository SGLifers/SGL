using SGL.Core;
static class HostingCreationChecks
{
    public static void Run(Action<bool,string> check)
    {
        var t=DateTimeOffset.UtcNow;string id=new('a',32);
        var menu=new HostControlState("menu","instance","","",0,null,[],[],["create"],""){RuntimeSession="runtime",CreationSupported=true};
        HostingLobbyCreation New()=>new(menu,new("TDM","Abyss"),t);
        HostControlState Result(string request="",string status="verified",string runtime="runtime")=>menu with{Phase="lobby",Code="ABC123",Actions=["start","select"],RuntimeSession=runtime,Selection=new(request.Length>0?request:id,status,"Native creation result")};
        var creation=New();creation.Acknowledge(new("requested","Creating"){RequestId=id});
        creation.Observe(Result(new('b',32)),HostingLobbyCreation.DefaultName,t.AddSeconds(2));check(!creation.Finished,"Stale native request completed another creation");
        creation.Observe(Result() with {Selection=null},HostingLobbyCreation.DefaultName,t.AddSeconds(2));check(!creation.Finished,"Lobby appeared before confirmation");
        creation.Observe(Result(),"Different name",t.AddSeconds(3));check(!creation.Created,"Wrong native lobby name was accepted");
        creation.Observe(Result() with {Actions=["team"]},HostingLobbyCreation.DefaultName,t.AddSeconds(3));check(!creation.Finished,"Map picker still covered a newly created lobby");
        creation.Observe(Result(),HostingLobbyCreation.DefaultName,t.AddSeconds(4));check(creation.Created&&creation.Finished,"Verified rotation lobby was not confirmed");
        creation=New();creation.Acknowledge(new("requested","Creating"){RequestId=id});creation.Observe(Result(status:"rejected"),"",t.AddSeconds(3));check(creation.Finished&&!creation.Created,"Rejected native creation was treated as success");
        creation=New();creation.Acknowledge(new("requested","Creating"){RequestId=id});creation.Observe(Result(runtime:"new-runtime"),HostingLobbyCreation.DefaultName,t.AddSeconds(3));check(creation.Finished&&!creation.Created,"Creation crossed game runtimes");
        creation=New();creation.Acknowledge(new("unconfirmed","Check the game"));check(creation.Finished&&!creation.Created,"Unconfirmed submission allowed a blind retry");
        creation=New();creation.Acknowledge(new("requested","Creating"){RequestId=id});creation.Observe(HostControlState.Unavailable(),"",t.AddSeconds(76));check(creation.Finished&&!creation.Created,"Creation wait was unbounded");
        creation=New();creation.Acknowledge(new("requested","Creating"){RequestId=id});
        creation.Observe(Result() with {Phase="match"},HostingLobbyCreation.DefaultName,t.AddSeconds(3));
        creation.Observe(Result(),HostingLobbyCreation.DefaultName,t.AddSeconds(4));
        check(creation.Finished&&!creation.Created,"Manual start left automatic start pending for the next lobby");
        bool rejected=false;try{(menu with{CreationSupported=false}).Command(id,1,"create","TDM","Abyss");}catch{rejected=true;}
        check(rejected,"Old collector accepted automatic lobby creation");
    }
}
