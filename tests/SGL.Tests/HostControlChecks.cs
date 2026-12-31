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
        Reject(()=>state.Command(id,1,"bots",value:"4",reason:"balance:on"),"Old collector accepted bot settings it cannot apply");
        var balanced=state with {BotSettingsSupported=true,BotAutoRebalance=false};
        check(balanced.Command(id,1,"bots",value:"4",reason:"balance:on").EndsWith("\n4\nbalance:on\n"),"Bot balance choice was lost from bounded command");
        Reject(()=>balanced.Command(id,1,"bots",value:"4",reason:"balance:maybe"),"Invalid bot balance value accepted");
        Reject(()=>balanced.Command(id,1,"bots",value:"8",reason:"fill:balance:on"),"A total-player target was silently sent as a bot count to an older collector");
        check((balanced with {BotFillSupported=true}).Command(id,1,"bots",value:"8",reason:"fill:balance:on").EndsWith("\n8\nfill:balance:on\n"),"Total-player target was lost in transit");
        check(HostingBotSettings.Read(null)==null,"No saved bot preference became an implicit override");
        foreach(bool enabled in new[]{true,false})
            check(HostingBotSettings.Read(new HostingBotSettings(enabled).ToJson())==new HostingBotSettings(enabled),"Bot preference failed round trip");
        foreach(string key in new[]{"count","totalPlayers"})
            foreach(int old in new[]{0,5,64})
                check(HostingBotSettings.Read(new JsonObject{[key]=old,["autoRebalance"]=false})==new HostingBotSettings(old>0),"Old bot switch was lost");
        var fill=balanced with {BotFillSupported=true,BotTeamBalanceSupported=true,BotLobbySupported=true,LobbyCapacity=12};
        check(fill.Command(id,1,"bots",value:"1",reason:"fill:lobby").EndsWith("\n1\nfill:lobby\n"),"Lobby toggle was lost");
        Reject(()=>(fill with {BotLobbySupported=false}).Command(id,1,"bots",value:"1",reason:"fill:lobby"),"Old bridge accepted a toggle");
        Reject(()=>(fill with {LobbyCapacity=null}).Command(id,1,"bots",value:"1",reason:"fill:lobby"),"Missing lobby size was guessed");
        Reject(()=>fill.Command(id,1,"bots",value:"8",reason:"fill:lobby"),"Custom target accepted as toggle");
        foreach(var bad in new JsonNode[]{new JsonObject{["count"]=-1,["autoRebalance"]=true},new JsonObject{["count"]=65,["autoRebalance"]=true},new JsonObject{["count"]=4},new JsonObject{["count"]=4,["autoRebalance"]="true"}})
            Reject(()=>HostingBotSettings.Read(bad),"Malformed saved bot preference was accepted");
        Reject(()=>state.Command(id,1,"console",value:"quit"),"An arbitrary command was accepted");
        Reject(()=>state.Command(id,1,"kick","departed"),"A departed player target was accepted");
        var json=new JsonObject{["profile"]=HostControlState.Profile,["host"]=true,["phase"]="match",["instance"]="instance",["state"]="match-state",["code"]="ABC123",
            ["players"]=new JsonArray(new JsonObject{["id"]="p1",["name"]="Alice",["teamId"]=0,["isHost"]=false,["isBot"]=false,["isSpectator"]=false}),
            ["teams"]=new JsonArray(new JsonObject{["id"]=0,["name"]="Alpha",["isSpectator"]=false}),["actions"]=new JsonArray("kick")};
        check(HostControlState.Parse(json).Allows("kick"),"Verified native control snapshot was lost");
        var initialBots=json.DeepClone().AsObject();initialBots["actions"]=new JsonArray("bots");initialBots["botCount"]=0;initialBots["botCanInitialize"]=true;
        check(HostControlState.Parse(initialBots) is {BotCanInitialize:true,BotCount:0} && HostControlState.Parse(initialBots).Allows("bots"),"Native bot initialization capability was discarded");
        initialBots["botSettingsProtocol"]=1;initialBots["botAutoRebalance"]=false;
        check(HostControlState.Parse(initialBots) is {BotSettingsSupported:true,BotAutoRebalance:false},"Native false balance setting was discarded");
        initialBots["botFillProtocol"]=1;initialBots["botLobbyProtocol"]=1;initialBots["lobbyCapacity"]=12;
        check(HostControlState.Parse(initialBots) is {LobbyCapacity:12,BotLobbySupported:true},"Lobby size was lost");
        check(HostControlState.Parse(initialBots).BotFillSupported,"Native total-population capability was lost");
        initialBots["botTeamBalanceProtocol"]=1;
        check(HostControlState.Parse(initialBots).BotTeamBalanceSupported,"Verified native bot-team balance capability was lost");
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
        string Connect(string connection,string eos)=>"[2026.12.11-06.00.13:831][576]LogNet: AddClientConnection: Added client connection: [UNetConnection] RemoteAddr: EOS:"+eos+":GameNetDriver:26, Name: "+connection+", Driver: Name:GameNetDriver Def:GameNetDriver NetDriverEOSBase_1, IsServer: YES, PC: NULL, Owner: NULL, UniqueId: INVALID";
        var rejoin=new HostingAccountResolver();var placeholder=state.Players[0] with {Name="Player 266",ConnectionId="IpConnection_123"};
        var connectedState=state with {Players=[placeholder,state.Players[1],state.Players[2]]};
        check(connectedState.Command(id,1,"kick",placeholder.Id).Contains("\np1\nIpConnection_123\n"),"Kick payload did not bind to the exact native connection");
        Reject(()=>connectedState.Command(id,1,"kick",placeholder.Id,"IpConnection_999"),"A kick could supply another connection");
        rejoin.Observe(Connect(placeholder.ConnectionId,account));rejoin.Observe(Login("Alice",account));
        check(rejoin.Resolve(placeholder,[placeholder])=="eos:"+account,"Rejoin placeholder bypassed connection-based identity");
        check(rejoin.DisplayName(placeholder,[placeholder])=="Alice","Placeholder name was not restored from exact connection/account evidence");
        check(rejoin.DisplayName(placeholder with {Name="Anonymous 1"},[placeholder])=="Anonymous 1","Intentional anonymous name was exposed");
        rejoin.Observe(Login("Alice",account).Replace("?InputMethod=","?Anonymous?InputMethod="));
        check(rejoin.DisplayName(placeholder,[placeholder])=="Player 266","Anonymous login exposed its original name");
        check(rejoin.Resolve(placeholder,[placeholder,placeholder with {Id="duplicate"}])==null,"Duplicate connection identities were accepted");
        check(rejoin.Resolve(state.Players[0] with {ConnectionId="IpConnection_999"},state.Players)==null,"Missing connection evidence fell back to an unsafe name match");
        var fakeConnection=new HostingAccountResolver();
        fakeConnection.Observe(Connect(placeholder.ConnectionId,account).Replace("LogNet: AddClientConnection:","LogChat: LogNet: AddClientConnection:"));
        fakeConnection.Observe(Connect(placeholder.ConnectionId,account).Replace("IsServer: YES","IsServer: NO"));
        check(fakeConnection.Resolve(placeholder,[placeholder])==null,"Chat or client connection became a server identity");
        rejoin.Observe(Connect(placeholder.ConnectionId,new string('b',32)));
        check(rejoin.Resolve(placeholder,[placeholder])==null,"Conflicting connection accounts were silently overwritten");
        var prefixed=state.Players[0] with {Name="[5] Alice"};
        var prefixResolver=new HostingAccountResolver();prefixResolver.Observe(Login("Alice",account));
        check(prefixResolver.Resolve(prefixed,[prefixed])=="eos:"+account,"SGA numeric name prefix blocked legacy account resolution");
        json["players"]!.AsArray().RemoveAt(1);json["players"]![0]!["connectionId"]="IpConnection_123";
        check(HostControlState.Parse(json).Players.Single().ConnectionId=="IpConnection_123","Native connection evidence was discarded");
        json["players"]![0]!["connectionId"]="EOS:"+account;
        check(HostControlState.Parse(json).Phase=="unavailable","Unbounded/non-native connection identity was accepted");
        string temp=Path.Combine(Path.GetTempPath(),"sgl-hostcontrol-check-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
        try
        {
            string log=Path.Combine(temp,"identity.log");
            var identityGame=new StatisticsGameSession(123,DateTimeOffset.UtcNow.AddMinutes(-1),"fixture",StatisticsScoreboard.VerifiedGameBuild);
            string stamp="["+DateTimeOffset.UtcNow.ToString("yyyy.MM.dd-HH.mm.ss:fff")+"]";
            string Current(string line)=>line.Replace("[2026.12.11-06.00.13:831]",stamp);
            File.WriteAllText(log,Current(Connect(placeholder.ConnectionId,account))+"\n"+new string('x',600_000)+"\n"+Current(Login("Alice",account))+"\n");
            var incremental=new HostingAccountResolver();for(int i=0;i<4;i++)incremental.Refresh(log,identityGame);
            check(incremental.Resolve(placeholder,[placeholder])=="eos:"+account && incremental.DisplayName(placeholder,[placeholder])=="Alice","Reading a long session lost early connection evidence");
            incremental.Refresh(log,identityGame with {ProcessId=456,StartedAt=DateTimeOffset.UtcNow.AddSeconds(5)});
            check(incremental.Resolve(placeholder,[placeholder])==null,"A new process inherited stale account evidence");
            File.WriteAllText(log,Current(Connect(placeholder.ConnectionId,account))+"\n"+Current(Login("Alice",account)));
            var fragmented=new HostingAccountResolver();fragmented.Refresh(log,identityGame);
            check(fragmented.DisplayName(placeholder,[placeholder])=="Player 266","Partial login line was treated as complete");
            File.AppendAllText(log,"\n");fragmented.Refresh(log,identityGame);
            check(fragmented.DisplayName(placeholder,[placeholder])=="Alice","Completing a fragmented login line lost its identity");
            var fingerprint=GlobalBanList.Fingerprint("eos:"+account);
            check(fingerprint.Length==64 && fingerprint!=GlobalBanList.Fingerprint("eos:"+new string('b',32)),"Ban fingerprints must identify distinct accounts");
            Reject(()=>GlobalBanList.Fingerprint("name:Alice"),"A name-only ban was accepted");
            var entry=new {fingerprint,name="Alice",reason="Test",createdAt=1700000000};
            var list=GlobalBanList.Parse(System.Text.Json.JsonSerializer.Serialize(new {revision=3,bans=new[]{entry}}));
            check(list.Revision==3 && list.Bans.Single().Fingerprint==fingerprint,"Shared ban was not parsed");
            Reject(()=>GlobalBanList.Parse(System.Text.Json.JsonSerializer.Serialize(new {revision=4,bans=new[]{entry,entry}})),"Duplicate ban accepted");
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
