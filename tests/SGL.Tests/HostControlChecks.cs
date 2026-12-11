using System.Text.Json.Nodes;
using SGL.Core;

static class HostControlChecks
{
    static HostControlState State()=>new("match","instance","match-state","ABC123",1,2,
        [new("p1","Alice",0,false,false,false),new("host","Host",1,false,true,false),new("bot","Bot",1,true,false,false)],
        [new(0,"Alpha",false),new(1,"Bravo",false),new(255,"Spectators",true)],
        ["restart","end","bots","team","kick"],""){RuntimeSession="current-runtime"};
    public static async Task Run(Action<bool,string> check)
    {
        void Reject(Action action,string message){bool failed=false;try{action();}catch(InvalidDataException){failed=true;}check(failed,message);}
        var state=State();string id=new('a',32);
        string wire=state.Command(id,DateTimeOffset.UtcNow.ToUnixTimeSeconds()+10,"team","p1","1");
        check(wire.Split('\n').Length==11 && wire.Contains("match-state\np1\n1\n"),"Host action lost its exact context/target");
        Reject(()=>state.Command(id,1,"kick","host"),"Host could be kicked");
        Reject(()=>state.Command(id,1,"kick","bot"),"Bot could be treated as a human kick target");
        Reject(()=>state.Command(id,1,"team","p1","42"),"Unknown team could be selected");
        Reject(()=>state.Command(id,1,"bots",value:"65"),"Excess bot count was accepted");
        Reject(()=>state.Command(id,1,"bots",value:"1\nend"),"Control line injection was accepted");
        Reject(()=>state.Command(id,1,"console",value:"quit"),"An arbitrary command was accepted");
        Reject(()=>state.Command(id,1,"kick","departed"),"A departed player target was accepted");
        var json=new JsonObject{["profile"]=HostControlState.Profile,["host"]=true,["phase"]="match",["instance"]="instance",["state"]="match-state",["code"]="ABC123",
            ["players"]=new JsonArray(new JsonObject{["id"]="p1",["name"]="Alice",["teamId"]=0,["isHost"]=false,["isBot"]=false,["isSpectator"]=false}),
            ["teams"]=new JsonArray(new JsonObject{["id"]=0,["name"]="Alpha",["isSpectator"]=false}),["actions"]=new JsonArray("kick")};
        check(HostControlState.Parse(json).Allows("kick"),"Verified native control snapshot was lost");
        json["players"]!.AsArray().Add(json["players"]![0]!.DeepClone());
        check(HostControlState.Parse(json).Phase=="unavailable","Duplicate native targets were accepted");
        var resolver=new HostingAccountResolver();string account=new('a',32);
        string Login(string name,string eos)=>"[2026.12.11-06.00.13:831][576]LogNet: Login request: ?Name="+name+"?InputMethod=MouseAndKeyboard userId: Epic:23 (EAS=[] EOS=["+eos+"]) platform: None";
        resolver.Observe(Login("Alice",account));
        check(resolver.Resolve(state.Players[0],state.Players)=="eos:"+account,"Genuine server login did not identify the selected player");
        check(resolver.Resolve(state.Players[1],state.Players)==null && resolver.Resolve(state.Players[2],state.Players)==null,"Host/bot ban identity was exposed");
        var collision=state.Players.Append(new HostPlayer("other","Alice",1,false,false,false)).ToArray();
        check(resolver.Resolve(state.Players[0],collision)==null,"Duplicate game names resolved to an account");
        resolver.Observe(Login("Alice",new string('b',32)));
        check(resolver.Resolve(state.Players[0],state.Players)==null,"Conflicting login identities were silently overwritten");
        var spoof=new HostingAccountResolver();spoof.Observe(Login("Alice",account).Replace("LogNet: Login request:","LogChat: LogNet: Login request:"));
        check(spoof.Resolve(state.Players[0],state.Players)==null,"Chat impersonated a native login record");
        spoof.Observe(Login("Alice?EOS=["+account+"]",""));
        check(spoof.Resolve(state.Players[0],state.Players)==null,"A player-supplied EOS query field became an account ID");
        var truncated=new HostingAccountResolver();var longName=new HostPlayer("long","abcdefghijklmnopqrst suffix",0,false,false,false);
        truncated.Observe(Login("abcdefghijklmnopqrst",account));
        check(truncated.Resolve(longName,[longName])=="eos:"+account,"Native twenty-character name truncation was not handled");
        string temp=Path.Combine(Path.GetTempPath(),"sgl-hostcontrol-check-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
        try
        {
            var bans=new HostingBanStore(temp);bans.Add("eos:"+account,"Alice","Reason");
            check(bans.Read().Single().Name=="Alice","Stable account ban was not persisted");
            bans.Add("eos:"+account,"Alice new name","Updated");
            check(bans.Read().Length==1 && Directory.GetFiles(Path.Combine(temp,"Hosting","BanBackups")).Length==1,"A rename duplicated a ban or skipped its backup");
            bans.Remove("eos:"+account);check(bans.Read().Length==0,"Unban did not remove the stable account");
            Reject(()=>bans.Add("name:Alice","Alice",""),"A name-only ban was accepted");
            string output=Path.Combine(temp,"bridge");Directory.CreateDirectory(output);
            var game=new StatisticsGameSession(123,DateTimeOffset.UtcNow.AddMinutes(-1),"test",StatisticsScoreboard.VerifiedGameBuild);
            File.WriteAllText(Path.Combine(output,"status.json"),new JsonObject{["hostControlProtocol"]=1,["runtimeSession"]="current-runtime"}.ToJsonString());
            File.WriteAllText(Path.Combine(output,"request.txt"),"scoreboard untouched");
            var client=new HostingControlClient(output);
            bool changedRuntime=false;
            try {await client.Execute(game,state with {RuntimeSession="previous-runtime"},"kick","p1");}
            catch(InvalidDataException){changedRuntime=true;}
            check(changedRuntime && !File.Exists(Path.Combine(output,"control-request.txt")),"A stale runtime snapshot could issue an action");
            async Task Respond(bool wrong)
            {
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(4));string request=Path.Combine(output,"control-request.txt");
                while(!File.Exists(request))await Task.Delay(10,timeout.Token);
                string[] parts=File.ReadAllText(request).Split(' ');
                string payload=File.ReadAllText(Path.Combine(output,"control-input-"+parts[1]+".txt"));
                check(payload.Contains("\nkick\ninstance\nABC123\nmatch-state\np1\n"),"Transport changed the selected target/context");
                var reply=new JsonObject{["protocolVersion"]=2,["requestId"]=parts[1],["command"]="hostcontrol",["success"]=true,
                    ["runtimeSession"]=wrong?"old-runtime":"current-runtime",["capturedAt"]=DateTimeOffset.UtcNow.ToString("O"),
                    ["data"]=new JsonObject{["profile"]=HostControlState.Profile,["status"]="requested",["message"]="Removal requested."}};
                SGL.Core.Json.Atomic(Path.Combine(output,"hostcontrol-"+parts[1]+".json"),reply.ToJsonString());
            }
            var response=Respond(false);var result=await client.Execute(game,state,"kick","p1");await response;
            check(result.Status=="requested" && File.ReadAllText(Path.Combine(output,"request.txt"))=="scoreboard untouched","Host control interfered with stats capture or lost acknowledgement");
            File.Delete(Path.Combine(output,"control-request.txt"));response=Respond(true);result=await client.Execute(game,state,"kick","p1");await response;
            check(result.Status=="unconfirmed" && Directory.GetFiles(output,"control-input-*.txt").Length==0,"Stale runtime acknowledged an action or left an executable request");
        }
        finally
        {
            if(!Path.GetFullPath(temp).StartsWith(Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(temp).StartsWith("sgl-hostcontrol-check-",StringComparison.Ordinal))throw new Exception("Unsafe test cleanup path");
            Directory.Delete(temp,true);
        }
    }
}
