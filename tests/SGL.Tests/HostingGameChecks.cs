using System.Text;
using System.Text.Json.Nodes;
using SGL.Core;

static class HostingGameChecks
{
    public static async Task Run(Action<bool,string> check)
    {
        const string world="World /Game/Maps/MAP_Abyss/Abyss_Main.Abyss_Main";
        JsonObject Memory(string where=world)=>new(){["status"]="resolved",["source"]="current_game_world",["world"]=where,
            ["modeInfo"]=new JsonObject{["name"]="King of the Hill",["source"]="game_state_variant",["world"]=where}};
        var data=Memory();
        var menu=new JsonObject{["status"]="resolved",["source"]="current_game_instance",["gameInstance"]="menu-instance",
            ["controls"]=new JsonObject{["profile"]=HostControlState.Profile,["host"]=true,["phase"]="menu",["instance"]="menu-instance",["state"]="",["code"]="",
                ["creationProtocol"]=2,["actions"]=new JsonArray("create"),["players"]=new JsonArray(),["teams"]=new JsonArray()}};
        var creation=HostingGameReader.Parse(menu).Controls;
        check(creation is {Phase:"menu"} && creation.Allows("create") && !creation.Allows("start"),"Native creation form was unavailable or allowed unrelated host actions");
        check(creation!.Command(new('a',32),1,"create","Team Deathmatch","Abyss").Contains("\ncreate\n"),"Native menu command was rejected");
        menu["controls"]!["actions"]!.AsArray().Add("kick");
        check(HostingGameReader.Parse(menu).Controls?.Phase=="unavailable","Menu proof allowed match moderation");
        check(HostingGameReader.Parse(data)==new HostingGameDetails("King of the Hill","Abyss","memory"),"Native mode/map labels were lost");
        var lobby=new JsonObject{["status"]="resolved",["source"]="current_game_instance",["gameInstance"]="current-instance",
            ["lobby"]=new JsonObject{["source"]="local_player_lobby_config",["host"]=true,["gameInstance"]="current-instance",["code"]="abc123",["name"]="Friday games"}};
        check(HostingGameReader.Parse(lobby)==new HostingGameDetails("","","memory","ABC123","Friday games"),"Native frontend lobby identity was lost or a map inferred");
        lobby["lobby"]!["gameInstance"]="old-instance";
        check(HostingGameReader.Parse(lobby)==HostingGameDetails.Unknown,"A lobby from another instance was accepted");
        lobby["lobby"]!["gameInstance"]="current-instance";lobby["lobby"]!["host"]=false;
        check(HostingGameReader.Parse(lobby)==HostingGameDetails.Unknown,"A client lobby was advertised as locally hosted");
        lobby["lobby"]!["host"]=true;lobby["lobby"]!["code"]="bad-code";
        check(HostingGameReader.Parse(lobby)==HostingGameDetails.Unknown,"Malformed native lobby identity was accepted");
        data["modeInfo"]!["world"]="stale world";
        check(HostingGameReader.Parse(data).Mode=="","Stale mode metadata was accepted");
        data=Memory("World /Game/Maps/MAP_WetOcean/WetOcean_Main.WetOcean_Main");
        check(HostingGameReader.Parse(data).Map=="","Custom map base world was presented as its title");
        string file=Guid.NewGuid().ToString(),save=Guid.NewGuid().ToString();
        data["customMap"]=new JsonObject{["status"]="resolved",["source"]="host_lobby_map_file_ids",["name"]="PORTALTOWN",["world"]=(string)data["world"]!,
            ["fileId"]=file,["loadedFileId"]=file,["selectedFileId"]=file,["saveId"]=save,["loadedSaveId"]=save,["selectedSaveId"]=save};
        check(HostingGameReader.Parse(data).Map=="PORTALTOWN","Verified custom title was lost");
        data["customMap"]!["selectedSaveId"]=Guid.NewGuid().ToString();
        check(HostingGameReader.Parse(data).Map=="","Stale lobby-selected custom title was used");
        data=Memory("World /Game/Maps/MAP_HangmanR3/HangmanR3_Main.HangmanR3_Main");
        check(HostingGameReader.Parse(data).Map=="","Arena Royale parent world was advertised as the arena");
        data["arena"]=new JsonObject{["status"]="resolved",["name"]="Outskirts",["source"]="voted_zone",["world"]=(string)data["world"]!};
        check(HostingGameReader.Parse(data).Map=="Outskirts","Selected Arena Royale zone was lost");

        string temp=Path.Combine(Path.GetTempPath(),"sgl-auto-stats-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
        try
        {
            string output=Path.Combine(temp,"output");Directory.CreateDirectory(output);
            var reader=new HostingGameReader(output);
            var game=new StatisticsGameSession(123,DateTimeOffset.UtcNow.AddMinutes(-1),"fixture",StatisticsScoreboard.VerifiedGameBuild);
            check(await reader.ReadAsync(game)==HostingGameDetails.Unknown,"Missing runtime status was treated as current game data");
            File.WriteAllText(Path.Combine(output,"status.json"),new JsonObject{["runtimeSession"]="fixture",["hostingProtocol"]=1}.ToJsonString());
            string scoreboardCommand=Path.Combine(output,"request.txt");File.WriteAllText(scoreboardCommand,"capture untouched");
            async Task Respond(bool stale, bool membership=false)
            {
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));
                string request=Path.Combine(output,"hosting-request.txt");
                while(!File.Exists(request))await Task.Delay(10,timeout.Token);
                string[] parts=(await File.ReadAllTextAsync(request,timeout.Token)).Split(' ');
                var report=new JsonObject{["protocolVersion"]=2,["command"]=parts[0],["requestId"]=parts[1],
                    ["runtimeSession"]=stale?"wrong-runtime":"fixture",["success"]=true,["capturedAt"]=DateTimeOffset.UtcNow.ToString("O"),["data"]=Memory()};
                if(membership)report["data"]=new JsonObject{["status"]="unavailable",["gameInstance"]="fixture-instance",["membership"]=new JsonObject{
                    ["state"]="member",["source"]="local_player_lobby_membership",["gameInstance"]="fixture-instance",["code"]="ABC123"}};
                SGL.Core.Json.Atomic(Path.Combine(output,parts[0]+"-"+parts[1]+".json"),report.ToJsonString());
            }
            var reply=Respond(false);var value=await reader.ReadAsync(game);await reply;
            check(value.Map=="Abyss" && File.ReadAllText(scoreboardCommand)=="capture untouched","Hosting transport lost labels or touched the scoreboard channel");
            File.Delete(Path.Combine(output,"hosting-request.txt"));reply=Respond(true);value=await reader.ReadAsync(game);await reply;
            check(value==HostingGameDetails.Unknown,"A different game runtime satisfied the hosting request");
            File.Delete(Path.Combine(output,"hosting-request.txt"));
            check(await reader.ReadAsync(game,kind:HostingReadKind.Activity)==HostingGameDetails.Unknown && !File.Exists(Path.Combine(output,"hosting-request.txt")),"An older collector received an unsupported activity request");
            File.WriteAllText(Path.Combine(output,"status.json"),new JsonObject{["runtimeSession"]="fixture",["hostingProtocol"]=1,["hostingReadProtocol"]=2}.ToJsonString());
            foreach(var kind in new[]{HostingReadKind.Activity,HostingReadKind.FinalXp,HostingReadKind.SnapshotWithXp})
            {
                reply=Respond(false);value=await reader.ReadAsync(game,kind:kind);await reply;
                check(value.Map=="Abyss" && File.ReadAllText(scoreboardCommand)=="capture untouched","Supplemental request crossed channels or lost response correlation");
                File.Delete(Path.Combine(output,"hosting-request.txt"));
            }
            check(await reader.ReadAsync(game,kind:HostingReadKind.Membership)==HostingGameDetails.Unknown && !File.Exists(Path.Combine(output,"hosting-request.txt")),"Old collector received an unsupported membership command");
            File.WriteAllText(Path.Combine(output,"status.json"),new JsonObject{["runtimeSession"]="fixture",["hostingProtocol"]=1,["hostingReadProtocol"]=2,["membershipProtocol"]=1}.ToJsonString());
            reply=Respond(false,true);value=await reader.ReadAsync(game,kind:HostingReadKind.Membership);await reply;
            check(value.Membership is {State:"member",RuntimeSession:"fixture",ObservationId.Length:32} && value.Membership.CapturedAt>game.StartedAt,"Ownership sample lost its correlation/freshness evidence");
            check(File.ReadAllText(Path.Combine(output,"hosting-request.txt")).StartsWith("membership ") && File.ReadAllText(scoreboardCommand)=="capture untouched","Membership read crossed into the scoreboard transport");
            File.Delete(Path.Combine(output,"hosting-request.txt"));

            // Shuffle verification and a timer read share one request file.
            // Both requests must complete without overwriting the other's nonce.
            using(var queueTimeout=new CancellationTokenSource(TimeSpan.FromSeconds(5)))
            {
                string channel=Path.Combine(output,"hosting-request.txt");
                var first=reader.ReadAsync(game,queueTimeout.Token);
                while(!File.Exists(channel))await Task.Delay(10,queueTimeout.Token);
                string firstRequest=await File.ReadAllTextAsync(channel,queueTimeout.Token);
                var second=reader.ReadAsync(game,queueTimeout.Token);
                await Task.Delay(30,queueTimeout.Token);
                check(File.ReadAllText(channel)==firstRequest&&!second.IsCompleted,"Concurrent Hosting read replaced an in-flight shuffle observation");
                await Respond(false);var firstValue=await first;
                while(File.ReadAllText(channel)==firstRequest)await Task.Delay(10,queueTimeout.Token);
                await Respond(false);var secondValue=await second;
                check(firstValue.Map=="Abyss"&&secondValue.Map=="Abyss","Serialized Hosting reads lost a correlated response");
                File.Delete(channel);
            }

            bool running=false;
            ModStore Store(string name,Action<int>? fault=null)
            {
                string root=Path.Combine(temp,name);Directory.CreateDirectory(root);File.WriteAllText(Path.Combine(root,GameInstallation.Executable),"game fixture");
                return new(root,Path.Combine(temp,"data"),()=>running,fault);
            }
            Dictionary<string,byte[]> Runtime()=>new(){["dwmapi.dll"]=Encoding.UTF8.GetBytes("proxy"),["ue4ss/UE4SS.dll"]=Encoding.UTF8.GetBytes("runtime"),["ue4ss/UE4SS-settings.ini"]=Encoding.UTF8.GetBytes("config"),["ue4ss/Mods/shared/UEHelpers/UEHelpers.lua"]=Encoding.UTF8.GetBytes("helper"),["ue4ss/Mods/mods.txt"]=Encoding.UTF8.GetBytes("Keybinds : 1\n")};
            int prepared=0;
            Task<Dictionary<string,byte[]>> Prepare(){prepared++;return Task.FromResult(Runtime());}
            var store=Store("fresh");running=true;
            bool rejected=false;try{await StatisticsSetup.EnsureAsync(store,temp,output,prepareRuntime:Prepare);}catch(InvalidOperationException){rejected=true;}
            check(rejected && prepared==0 && !Directory.Exists(Path.Combine(store.Root,"ue4ss")),"Running-game setup downloaded or installed dependencies");
            running=false;
            string? backup=await StatisticsSetup.EnsureAsync(store,temp,output,prepareRuntime:Prepare);
            check(backup!=null && Directory.Exists(backup) && store.RuntimeInstalled && store.LocalScoreboardCurrent(),"Automatic setup did not install runtime and collector together");
            check(store.Installed().Length==0 && !Directory.Exists(Path.Combine(store.Root,"ue4ss/Mods/BotChatter")),"Automatic setup enabled an unrelated community mod");
            check(await StatisticsSetup.EnsureAsync(store,temp,output,prepareRuntime:Prepare)==null && prepared==1 && store.Backups().Length==1,"Current setup reinstalled dependencies or created redundant backups");
            File.Delete(Path.Combine(store.Root,"ue4ss/UE4SS.dll"));
            await StatisticsSetup.EnsureAsync(store,temp,output,prepareRuntime:Prepare);
            check(store.StatisticsRuntimeReady && store.LocalScoreboardCurrent() && prepared==2,"Missing owned runtime dependency was not repaired automatically");
            File.AppendAllText(Path.Combine(store.Root,"ue4ss/Mods/SGLStatsPoC/Scripts/main.lua"),"-- user edit");
            rejected=false;try{await StatisticsSetup.EnsureAsync(store,temp,output,prepareRuntime:Prepare);}catch(IOException){rejected=true;}
            check(rejected && File.ReadAllText(Path.Combine(store.Root,"ue4ss/Mods/SGLStatsPoC/Scripts/main.lua")).EndsWith("-- user edit"),"Automatic update overwrote unknown collector edits");
            var failed=Store("fault",_=>throw new IOException("fixture failure"));
            rejected=false;try{await StatisticsSetup.EnsureAsync(failed,temp,output,prepareRuntime:Prepare);}catch(IOException){rejected=true;}
            check(rejected && !File.Exists(Path.Combine(failed.Root,"dwmapi.dll")) && !File.Exists(Path.Combine(failed.Root,"ue4ss/UE4SS.dll")),"Failed automatic setup left a partial runtime");
        }
        finally {Directory.Delete(temp,true);}
    }
}
