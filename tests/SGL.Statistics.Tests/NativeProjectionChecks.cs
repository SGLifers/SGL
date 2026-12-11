using System.Text.Json.Nodes;
using SGL.Core;

static class NativeProjectionChecks
{
    public static JsonObject Fixture(string rowId="row-0")
    {
        string[] tags=["Assists","ShotsFired","Hits","PrecisionHits","Reloads","PortalsFired","PortalsPlaced"];
        string[] keys=["Player.Team","Player.Platform","Match.GameMode","Match.VariantCategory","Match.Map","Match.MapCategory","Event.Weapon","Player.Faction"];
        string[] values=["0","Steam","PortalWarsGameVariant:GV_Deathmatch_Team_1round_Default","VariantCategory.Arena.Deathmatch","GF1047MapData:MapData_Abyss","MapCategory.Arena","loadoutItem:706B0E254A33CC7E50D537B0C3C004DF","PortalWarsFactionDefinition:Faction_Generic"];
        var entries=new JsonArray();
        foreach(var tag in tags)
        {
            var context=new JsonArray();
            for(int i=0;i<keys.Length;i++) context.Add(new JsonObject{["keyIndex"]=100+i,["keyNumber"]=0,["valueIndex"]=200+i,["valueNumber"]=0,["keyName"]="GameStatsContext."+keys[i],["valueName"]=values[i]});
            entries.Add(new JsonObject{["stat"]="GameStats.Player."+tag,["value"]=tag=="Assists"?0:2,["contextId"]="private-runtime-fingerprint",["context"]=context});
        }
        return new JsonObject{["status"]="collected",["namesStatus"]="resolved",["rows"]=new JsonArray(new JsonObject{["rowId"]=rowId,["status"]="collected",["entries"]=entries})};
    }
    static void Check(bool value,string text){if(!value)throw new Exception(text);Console.WriteLine("PASS "+text);}
    public static async Task Transport(string directory)
    {
        Directory.CreateDirectory(directory);
        foreach(bool wrongRuntime in new[]{false,true})
        {
            var f=Fixture();var requested=StatisticsNativeCounters.NameRequests(f);
            string command=Path.Combine(directory,"request.txt");if(File.Exists(command))File.Delete(command);
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var pending=new ScoreboardFileCapture(directory).ResolveContextNamesAsync(f,new JsonObject{["counterNamesProtocol"]=StatisticsNativeCounters.NamesProfile},"runtime-test",deadline.Token);
            while(!File.Exists(command))await Task.Delay(10,deadline.Token);
            string id=File.ReadAllText(command).Split(' ')[1];
            var names=new JsonArray(requested.Select(n=>(JsonNode)new JsonObject{["index"]=n!["index"]!.DeepClone(),["number"]=n["number"]!.DeepClone(),["text"]="Existing name"}).ToArray());
            var response=new JsonObject{["requestId"]=id,["runtimeSession"]=wrongRuntime?"old-runtime":"runtime-test",["command"]="names",["protocolVersion"]=2,["success"]=true,["capturedAt"]=DateTimeOffset.UtcNow.ToString("O"),["data"]=new JsonObject{["profile"]=StatisticsNativeCounters.NamesProfile,["status"]="resolved",["names"]=names}};
            string path=Path.Combine(directory,"names-"+id+".json"),temp=path+".tmp";
            File.WriteAllText(temp,response.ToJsonString());File.Move(temp,path);
            bool rejected=false;try{await pending;}catch(InvalidDataException){rejected=true;}
            Check(rejected==wrongRuntime,"name transport validates request and runtime: "+(wrongRuntime?"stale rejected":"current resolved"));
            Check(!File.Exists(Path.Combine(directory,"names-"+id+".txt")),"name transport cleans up its request input");
        }
    }
    public static void Run()
    {
        var gun=Fixture();var gunEntries=gun["rows"]![0]!["entries"]!.AsArray();
        foreach(var entry in gunEntries)
        {
            entry!["context"]![2]!["valueName"]="PortalWarsGameVariant:GV_GunGame_FFA_Default";
            entry["context"]![3]!["valueName"]="VariantCategory.Arena.GunGame";
        }
        var kill=gunEntries[0]!.DeepClone();kill["stat"]="GameStats.Player.Kills";kill["value"]=1;
        for(int i=1;i<=25;i++)
        {
            var weaponKill=kill.DeepClone();weaponKill["context"]![6]!["valueName"]="loadoutitem:"+i.ToString("x32");gunEntries.Add(weaponKill);
        }
        var gunWire=StatisticsNativeCounters.ProjectRow(gun,"row-0",false,0)!;
        Check(gunWire["weapons"]!.AsArray().Sum(w=>(long?)w!["counts"]!["kills"]??0)==25,
            "Gun Game preserves 25 verified kills across 25 disjoint weapon contexts");
        gunEntries.Add(gunEntries[^1]!.DeepClone());
        Check(StatisticsNativeCounters.ProjectRow(gun,"row-0",false,0)==null,"duplicate Gun Game weapon kills cannot inflate totals");
        gunEntries.RemoveAt(gunEntries.Count-1);gunEntries[^1]!["context"]![4]!["valueName"]="GF1047MapData:MapData_Core";
        Check(StatisticsNativeCounters.ProjectRow(gun,"row-0",false,0)==null,"Gun Game kills cannot mix different match contexts");
        var unrelated=Fixture();kill=unrelated["rows"]![0]!["entries"]![0]!.DeepClone();kill["stat"]="GameStats.Player.Kills";
        unrelated["rows"]![0]!["entries"]!.AsArray().Add(kill);
        var unrelatedWire=StatisticsNativeCounters.ProjectRow(unrelated,"row-0",false,0)!;
        Check(unrelatedWire["weapons"]![0]!["counts"]!.AsObject().Count==7 && !unrelatedWire.ToJsonString().Contains("\"kills\""),
            "unverified modes retain original counters without native kill fallback");
        var arena=Fixture();
        foreach(var entry in arena["rows"]![0]!["entries"]!.AsArray())
        {
            var context=entry!["context"]!.AsArray();
            context[2]!["valueName"]="PortalWarsGameVariant:GV_Hangman_Team_1BiomeVote";
            context[3]!["valueName"]="VariantCategory.Hangman";context[4]!["valueName"]="GF1047MapData:MapData_HangmanR3";context[5]!["valueName"]="MapCategory.Hangman";
            context.Add(new JsonObject{["keyIndex"]=108,["keyNumber"]=0,["valueIndex"]=208,["valueNumber"]=0,["keyName"]="GameStatsContext.Player.Biome",["valueName"]="North"});
        }
        var arenaWire=StatisticsNativeCounters.ProjectRow(arena,"row-0",false,0);
        Check((string?)arenaWire?["context"]?["biome"]=="North" && arenaWire["weapons"]![0]!["counts"]!.AsObject().Count==7,"Arena Royale retains its biome context and all seven counters");
        arena["rows"]![0]!["entries"]![0]!["context"]![8]!["valueName"]="South";
        Check(StatisticsNativeCounters.ProjectRow(arena,"row-0",false,0)==null,"different biome contexts are withheld rather than merged");
        arena["rows"]![0]!["entries"]![0]!["context"]![8]!["valueName"]="North";
        arena["rows"]![0]!["entries"]![0]!["context"]![2]!["valueName"]="PortalWarsGameVariant:GV_Deathmatch_Team_1round_Default";
        Check(StatisticsNativeCounters.ProjectRow(arena,"row-0",false,0)==null,"biome metadata cannot be applied to unrelated modes");
        var f=Fixture();var wire=StatisticsNativeCounters.ProjectRow(f,"row-0",false,0)!;
        Check(wire["weapons"]![0]!["counts"]!.AsObject().Count==7 && (long?)wire["weapons"]![0]!["counts"]!["assists"]==0,"all seven counts preserve explicit zero");
        Check(!wire.ToJsonString().Contains("Index")&&!wire.ToJsonString().Contains("contextId")&&!wire.ToJsonString().Contains("private-runtime"),"wire contains readable dimensions without runtime identifiers");
        Check(StatisticsNativeCounters.ProjectRow(f,"row-0",true,0)==null&&StatisticsNativeCounters.ProjectRow(f,"row-0",false,1)==null,"bot rows and inconsistent team evidence omit native counts");
        var entries=f["rows"]![0]!["entries"]!.AsArray();entries.RemoveAt(0);
        Check(!StatisticsNativeCounters.ProjectRow(f,"row-0",false,0)!["weapons"]![0]!["counts"]!.AsObject().ContainsKey("assists"),"absent counters stay unknown");
        var duplicate=entries[0]!.DeepClone();entries.Add(duplicate);
        Check(StatisticsNativeCounters.ProjectRow(f,"row-0",false,0)==null,"overlapping stat and weapon contexts are withheld");
        duplicate["context"]![6]!["valueName"]="loadoutitem:00000000000000000000000000000001";
        Check(StatisticsNativeCounters.ProjectRow(f,"row-0",false,0)!["weapons"]!.AsArray().Count==2,"distinct weapon contexts remain separate in the upload");
        duplicate["context"]![0]!["valueName"]="1";
        Check(StatisticsNativeCounters.ProjectRow(f,"row-0",false,null)==null,"different nonweapon context dimensions are never summed");
        duplicate["context"]![0]!["valueName"]="0";duplicate["value"]=1_000_000_000_000L;
        Check(StatisticsNativeCounters.ProjectRow(f,"row-0",false,0)==null,"oversize aggregate falls back to ordinary scoreboard");
        f=Fixture();var requests=StatisticsNativeCounters.NameRequests(f);
        Check(requests.Count==16,"repeated runtime name pairs are resolved only once");
        var names=new JsonArray(requests.Select(n=>(JsonNode)new JsonObject{["index"]=n!["index"]!.DeepClone(),["number"]=n["number"]!.DeepClone(),["text"]="Existing name"}).ToArray());
        StatisticsNativeCounters.ResolveNames(f,requests,names);
        Check((string?)f["rows"]![0]!["entries"]![0]!["context"]![0]!["valueName"]=="Existing name","runtime resolution attaches readable names locally");
        names[0]!["index"]=123456;
        bool rejected=false;try{StatisticsNativeCounters.ResolveNames(f,requests,names);}catch(InvalidDataException){rejected=true;}
        Check(rejected,"unrequested runtime name response is rejected");
    }
}
