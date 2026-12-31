using System.Text;
using System.Text.Json.Nodes;
using SGL.Core;

static class ScoreboardChecks
{
    static void Check(bool value, string name) { if (!value) throw new Exception(name); Console.WriteLine("PASS " + name); }
    static void Reject(Action action, string name) { bool rejected=false; try { action(); } catch(InvalidDataException) { rejected=true; } Check(rejected,name); }
    static string Line(string text) => "[2026.11.28-23.30.00:000][123]" + text + "\n";
    static string Start(string mode="Domination") => Line("LogGF1047Experience: Starting experience load (SERVER): Default__EXP_"+mode+"_C");
    static string Outcome => Line("LogGF1047Experience: SetExperienceOutcome called:")+"Tag: Experience.Outcome.Winner\nReason:TimeLimit\nWinners:\n- Team_0\nScores:\nTeam_0 = 7\nRénée = 1200\nTeam_1 = 4\nOther = 900\n";
    static string Match => Line("LogLoad: LoadMap: /Game/Maps/Abyss?listen")+Start()+Outcome+Start("PostGame_Generic");
    static StatisticsGameSession Game(string generation="generation") => new(42,DateTimeOffset.UtcNow.AddMinutes(-1),generation,new string('A',64));
    public static JsonObject Report(ScoreboardCaptureRequest request)
    {
        var rows=new JsonArray();
        foreach(string name in new[]{"Rénée","Other"})
        {
            var cells=new JsonArray();
            string[] labels=["XP","Kills","Damage","Deaths"], values=["1,200","2","35","0"];
            for(int i=0;i<labels.Length;i++)cells.Add(new JsonObject { ["index"]=i+1,["label"]=labels[i],["unlabeled"]=false,["text"]=values[i] });
            rows.Add(new JsonObject { ["rowId"]="row-"+rows.Count,["sourceObject"]="stats-"+rows.Count,["gameName"]=name,["isBot"]=false,["cells"]=cells });
        }
        return new JsonObject { ["schemaVersion"]=1,["protocolVersion"]=2,["requestId"]=request.Id,["runtimeSession"]="runtime-test",
            ["command"]="capture",["success"]=true,["capturedAt"]=DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
            ["data"]=new JsonObject { ["status"]="captured",["localOnly"]=true,["hostAuthority"]=true,["phase"]="Experience.Name.PostGame",
                ["mapAsset"]="/Game/Maps/Abyss",["playerCount"]=2,["build"]=new JsonObject { ["gameExecutableSha256"]=request.Game.ExecutableSha256 },
                ["boards"]=new JsonArray(new JsonObject { ["columns"]=new JsonArray("XP","Kills","Damage","Deaths"),["isFreeForAll"]=false,
                    ["teams"]=new JsonArray(new JsonObject { ["index"]=1,["players"]=rows }) }) } };
    }
    public static async Task Run(string folder, string? export = null)
    {
        Directory.CreateDirectory(folder);
        var timing=StatisticsScoreboard.LocalTiming(new JsonObject { ["startedAtRaw"]="2026.11.28-23.30.00:123",["endedAtRaw"]="2026.11.28-23.31.02:623" });
        Check((double?)timing["durationSeconds"]==62.5 && (string?)timing["clockStatus"]=="unverified_game_log","local duration retains raw unverified log timing");
        Check(StatisticsScoreboard.LocalTiming(new JsonObject { ["startedAtRaw"]="invalid",["endedAtRaw"]="2026.11.28-23.31.02:623" })["durationSeconds"]==null,"invalid timing never fabricates a duration");
        using var journal=new StatisticsJournal(Path.Combine(folder,"scoreboards.sqlite"),"collector","generation");
        var game=Game();
        long offset=0;
        void Ingest(string text) { byte[] bytes=Encoding.UTF8.GetBytes(text); journal.Ingest(bytes,offset);offset+=bytes.Length; }
        Ingest(Match);
        var target=journal.ScoreboardPending()!.Value;
        var request=new ScoreboardCaptureRequest(Guid.NewGuid().ToString("N"),target.Id,target.EndOffset,Game(),DateTimeOffset.UtcNow);
        string sealedBody=journal.Next(long.MaxValue)!.Value.Body;
        var report=Report(request);
        report["data"]!["boards"]![0]!["teams"]![0]!["name"]="Green";
        var attached=StatisticsScoreboard.Attach(target.Log,request,report);
        Check((string?)attached["participantLinks"]?[0]?["logParticipantId"]!=null,"unique local name evidence links without a Discord claim");
        Check((bool?)attached["participantLinks"]?[0]?["discordIdentityVerified"]==false,"observed game name never verifies Discord identity");
        foreach(var change in new Action<JsonObject>[] {
            r=>r["requestId"]=Guid.NewGuid().ToString("N"),r=>r["capturedAt"]="2020-01-01T00:00:00Z",
            r=>r["data"]!["mapAsset"]="/Different/Map",r=>r["data"]!["phase"]="Experience.Name.Primary",
            r=>r["data"]!["build"]!["gameExecutableSha256"]=new string('B',64),
            r=>r["data"]!["boards"]![0]!["teams"]![0]!["name"]="invalid\nname",
            r=>r["data"]!["boards"]![0]!["teams"]![0]!["index"]=0,
            r=>r["data"]!["boards"]![0]!["teams"]![0]!["gameTeamId"]=-1,
            r=>r["data"]!["boards"]![0]!["teams"]![0]!["gameTeamId"]=32,
            r=>r["data"]!["boards"]![0]!["teams"]![0]!["gameTeamId"]=true,
            r=>r["data"]!["boards"]![0]!["teams"]![0]!["players"]![1]!["sourceObject"]="stats-0" })
        { var bad=report.DeepClone().AsObject();change(bad);Reject(()=>StatisticsScoreboard.Attach(target.Log,request,bad),"stale/wrong nonce, map, phase, build or duplicate rows rejected"); }
        var duplicateIds=report.DeepClone().AsObject();
        var firstTeam=duplicateIds["data"]!["boards"]![0]!["teams"]![0]!;
        firstTeam["gameTeamId"]=7;
        var anotherTeam=firstTeam.DeepClone();anotherTeam["index"]=2;anotherTeam["players"]=new JsonArray();
        duplicateIds["data"]!["boards"]![0]!["teams"]!.AsArray().Add(anotherTeam);
        Reject(()=>StatisticsScoreboard.Attach(target.Log,request,duplicateIds),"same game team ID in different display groups is rejected");
        var duplicate=report.DeepClone().AsObject();
        duplicate["data"]!["boards"]![0]!["teams"]![0]!["players"]![1]!["gameName"]="Rénée";
        var ambiguous=StatisticsScoreboard.Attach(target.Log,request,duplicate);
        Check(ambiguous["participantLinks"]!.AsArray().All(p=>p!["logParticipantId"]==null),"duplicate names retained without guessed participant links");
        var bot=report.DeepClone().AsObject();bot["data"]!["boards"]![0]!["teams"]![0]!["players"]![0]!["isBot"]=true;
        Check(StatisticsScoreboard.Attach(target.Log,request,bot)["participantLinks"]![0]!["logParticipantId"]==null,"bot names never link to log player identity");
        Check(journal.SaveScoreboard(target.Id,attached) && !journal.SaveScoreboard(target.Id,attached),"first scoreboard attachment is durable and duplicate attachment is ignored");
        string exported=journal.ExportLocalMatch(target.Id);
        Check(File.Exists(exported) && (string?)JsonNode.Parse(File.ReadAllText(exported))?["scoreboard"]?["status"]=="attached","combined match is exported locally");
        Check(journal.Next(long.MaxValue)!.Value.Body==sealedBody && !sealedBody.Contains("scoreboard"),"local attachment never changes sealed cloud observation");
        Ingest(Start("KOTH")+Outcome+Start("PostGame_Generic"));
        var cloudTarget=journal.ScoreboardPending()!.Value;
        var cloudRequest=request with { ObservationId=cloudTarget.Id,EndOffset=cloudTarget.EndOffset,Game=game with { ExecutableSha256=StatisticsScoreboard.VerifiedGameBuild } };
        var cloudReport=Report(cloudRequest);
        cloudReport["data"]!["boards"]![0]!["teams"]![0]!["name"]="Équipe verte";
        cloudReport["data"]!["boards"]![0]!["teams"]![0]!["gameTeamId"]=7;
        var cloudDetail=StatisticsScoreboard.Attach(cloudTarget.Log,cloudRequest,cloudReport);
        cloudReport["nativeCounters"]=new JsonObject{["localOnly"]=true,["privateCounterSample"]="GameStats.Player.ShotsFired"};
        cloudReport["data"]!["nativeCounterSchema"]=new JsonObject{["contextPropertyAddress"]=123456};
        cloudReport["data"]!["boards"]![0]!["teams"]![0]!["players"]![0]!["nativeCounterLocator"]=new JsonObject{["address"]=987654};
        var counterCloud=StatisticsScoreboard.UploadObservation(cloudTarget.Log,StatisticsScoreboard.Attach(cloudTarget.Log,cloudRequest,cloudReport));
        Check(!counterCloud.ToJsonString().Contains("nativeCounter") && !counterCloud.ToJsonString().Contains("GameStats.Player.ShotsFired")
            && !counterCloud.ToJsonString().Contains("123456") && !counterCloud.ToJsonString().Contains("987654"),"experimental counter values contexts and addresses are excluded from cloud uploads");
        Check(StatisticsScoreboard.SupportsUpload(cloudTarget.Log,cloudDetail),"cloud collection is limited to verified modes and builds");
        var cloud=StatisticsScoreboard.UploadObservation(cloudTarget.Log,cloudDetail);
        var localReport=cloudReport.DeepClone().AsObject();
        var localPlayers=localReport["data"]!["boards"]![0]!["teams"]![0]!["players"]!.AsArray();
        localPlayers[0]!["isLocalPlayer"]=true;
        var localCloud=StatisticsScoreboard.UploadObservation(cloudTarget.Log,StatisticsScoreboard.Attach(cloudTarget.Log,cloudRequest,localReport));
        Check((string?)localCloud["scoreboard"]!["localRowId"]=="row-0" && cloud["scoreboard"]!["localRowId"]==null,
            "only a positively identified local player marks the listen host");
        var nativeReport=cloudReport.DeepClone().AsObject();
        nativeReport["nativeCounters"]=NativeProjectionChecks.Fixture();
        foreach(var entry in nativeReport["nativeCounters"]!["rows"]![0]!["entries"]!.AsArray())entry!["context"]![0]!["valueName"]="7";
        var nativeCloud=StatisticsScoreboard.UploadObservation(cloudTarget.Log,StatisticsScoreboard.Attach(cloudTarget.Log,cloudRequest,nativeReport));
        Check(nativeCloud["scoreboard"]!["rows"]![0]!["nativeCounters"]?["weapons"]?[0]?["counts"]?.AsObject().Count==7
            && nativeCloud["scoreboard"]!["rows"]![1]!["nativeCounters"]==null
            && !nativeCloud.ToJsonString().Contains("contextId") && !nativeCloud.ToJsonString().Contains("keyIndex") && !nativeCloud.ToJsonString().Contains("987654"),
            "only resolved counters for their matching row enter cloud projection");
        Check((string?)cloud["scoreboard"]?["rows"]?[0]?["teamName"]=="Équipe verte","native upload preserves the scoreboard team display name");
        Check((int?)cloud["scoreboard"]?["rows"]?[0]?["gameTeamId"]==7,"game team identity is preserved independently of display group ordinal");
        var labeled=cloudReport.DeepClone().AsObject();var labeledData=labeled["data"]!;
        labeledData["world"]="world";labeledData["gameState"]="state";
        labeledData["modeInfo"]=new JsonObject { ["name"]="King of the Hill",["source"]="game_state_variant",["world"]="world",["gameState"]="state" };
        const string fileId="eeabb1c1-7bbc-4c1d-aad3-03bbbe10030f",saveId="06ddbb6c-95e3-4541-80c4-ae059e31641c";
        labeledData["customMap"]=new JsonObject { ["status"]="resolved",["name"]="PORTALTOWN",["author"]="CXG PLAYS",
            ["fileId"]=fileId,["loadedFileId"]=fileId,["selectedFileId"]=fileId,["saveId"]=saveId,["loadedSaveId"]=saveId,["selectedSaveId"]=saveId,
            ["world"]="world",["gameState"]="state",["source"]="host_lobby_map_file_ids" };
        var labeledCloud=StatisticsScoreboard.UploadObservation(cloudTarget.Log,StatisticsScoreboard.Attach(cloudTarget.Log,cloudRequest,labeled));
        Check((string?)labeledCloud["scoreboard"]?["modeName"]=="King of the Hill" && (string?)labeledCloud["scoreboard"]?["customMap"]?["name"]=="PORTALTOWN",
            "memory mode and custom map labels survive bounded upload projection");
        Check(!labeledCloud.ToJsonString().Contains("selectedFileId") && !labeledCloud.ToJsonString().Contains("gameState"),"world diagnostics remain local");
        foreach(string key in new[]{"selectedFileId","loadedSaveId","world","gameState"})
        {
            var stale=labeled.DeepClone().AsObject();stale["data"]!["customMap"]![key]="mismatch";
            Reject(()=>StatisticsScoreboard.Attach(cloudTarget.Log,cloudRequest,stale),"stale custom-map metadata rejected: "+key);
        }
        var staleMode=labeled.DeepClone().AsObject();staleMode["data"]!["modeInfo"]!["world"]="other-world";
        Reject(()=>StatisticsScoreboard.Attach(cloudTarget.Log,cloudRequest,staleMode),"mode label belongs to the captured world");
        var groups=JsonNode.Parse("""
            [{"teamIndex":1,"nativeMatchStats":{"counts":{"bestOnTeam":1,"teabags":4}}},
             {"teamIndex":1,"nativeMatchStats":{"counts":{"bestOnTeam":1}}},
             {"teamIndex":2,"nativeMatchStats":{"counts":{"bestOnTeam":1}}}]
            """)!.AsArray();
        StatisticsScoreboard.RemoveConflictingFfaAwards(groups);
        Check(groups[0]!["nativeMatchStats"]!["counts"]!["bestOnTeam"]==null &&
            (int?)groups[0]!["nativeMatchStats"]!["counts"]!["teabags"]==4 && groups[1]!["nativeMatchStats"]==null &&
            (int?)groups[2]!["nativeMatchStats"]!["counts"]!["bestOnTeam"]==1, "FFA drops only conflicting team awards");
        var ffaReport=cloudReport.DeepClone().AsObject();ffaReport["data"]!["boards"]![0]!["isFreeForAll"]=true;
        var ffaCloud=StatisticsScoreboard.UploadObservation(cloudTarget.Log,StatisticsScoreboard.Attach(cloudTarget.Log,cloudRequest,ffaReport));
        Check(ffaCloud["scoreboard"]!["rows"]![0]!["gameTeamId"]==null && ffaCloud["scoreboard"]!["rows"]![0]!["teamName"]==null,"FFA uploads omit team metadata");
        Check(cloud["participants"]!.AsArray().Count==0 && !cloud.ToJsonString().Contains("sourceObject") && !cloud.ToJsonString().Contains("gameProcessId"),"cloud projection contains bounded display evidence without local process diagnostics or claimed identities");
        Check(journal.SaveScoreboard(cloudTarget.Id,cloudDetail,true) && !journal.SaveScoreboard(cloudTarget.Id,cloudDetail,true),"one immutable cloud observation queued atomically with attachment");
        while(journal.Next(long.MaxValue) is {} queued && (string?)JsonNode.Parse(queued.Body)?["source"]!="scoreboard")
            journal.Delivery(queued.Id,"published",0,0);
        var wire=journal.Next(long.MaxValue)!.Value;
        Check(wire.Body==cloud.ToJsonString(),"retry uses the exact sealed native scoreboard payload");
        if(export!=null)
        {
            File.WriteAllText(export,new JsonArray(cloudTarget.Log.DeepClone(),cloud.DeepClone()).ToJsonString());
            File.WriteAllText(export+".metadata.json",new JsonArray(cloudTarget.Log.DeepClone(),labeledCloud.DeepClone()).ToJsonString());
            File.WriteAllText(export+".counters.json",new JsonArray(cloudTarget.Log.DeepClone(),nativeCloud.DeepClone()).ToJsonString());
        }
        Ingest(Start("PostGame_Generic"));
        Check(journal.ScoreboardPending()==null,"duplicate terminal event never queues another capture");

        int calls=0;
        await using(var session=new StatisticsScoreboardSession((r,_)=>{calls++;return Task.FromResult(Report(r));},_=>{},TimeSpan.Zero,TimeSpan.Zero))
        {
            Ingest(Start()+Outcome+Start("PostGame_Generic"));
            string second=journal.ScoreboardPending()!.Value.Id;
            Check(second!=target.Id,"successive matches retain separate parser identities");
            await session.TickAsync(journal,game,default);await session.TickAsync(journal,game,default);await session.TickAsync(journal,game,default);
            Check(calls==1 && (string?)journal.LocalMatch(second)?["scoreboard"]?["status"]=="attached","one automatic capture per completed match across repeated ticks");
            Ingest(Start()+Outcome+Start("Intermission_Generic"));
            await session.TickAsync(journal,game,default);
            Check(calls==1,"intermission never requests a scoreboard");
            Ingest(Start()+Outcome+Start("PostGame_Generic"));
            await session.TickAsync(journal,game,default);await session.TickAsync(journal,game,default);
            Check(calls==2,"one final capture after multiple rounds");
        }
        var late=new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        ScoreboardCaptureRequest? lateRequest=null;
        await using(var session=new StatisticsScoreboardSession((r,c)=>{lateRequest=r;return late.Task.WaitAsync(c);},_=>{},TimeSpan.Zero))
        {
            Ingest(Start()+Outcome+Start("PostGame_Generic"));
            string id=journal.ScoreboardPending()!.Value.Id;
            await session.TickAsync(journal,game,default);
            Ingest(Start());
            await session.TickAsync(journal,game,default);
            late.TrySetResult(Report(lateRequest!));
            Check((string?)journal.LocalMatch(id)?["scoreboard"]?["status"]=="cancelled","new match cancels outstanding capture and discards its late response");
        }
        Ingest(Outcome+Start("PostGame_Generic"));
        string stopped=journal.ScoreboardPending()!.Value.Id;
        var stopCapture=new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        var closing=new StatisticsScoreboardSession((_,c)=>stopCapture.Task.WaitAsync(c),_=>{},TimeSpan.Zero);
        await closing.TickAsync(journal,game,default);await closing.DisposeAsync();
        Check((string?)journal.LocalMatch(stopped)?["scoreboard"]?["status"]=="cancelled","closing/identity switch cancels capture without losing log match");
        string missing=Path.Combine(folder,"missing-mod");
        await using(var unavailable=new StatisticsScoreboardSession(new ScoreboardFileCapture(missing).CaptureAsync,_=>{},TimeSpan.Zero))
        {
            Ingest(Start()+Outcome+Start("PostGame_Generic"));
            string id=journal.ScoreboardPending()!.Value.Id;
            await unavailable.TickAsync(journal,game,default);await unavailable.TickAsync(journal,game,default);
            Check((string?)journal.LocalMatch(id)?["scoreboard"]?["status"]=="unavailable" && journal.Next(long.MaxValue)!=null,"missing mod preserves log results and reports local capture unavailability");
        }
        Ingest(Start()+Outcome+Start("PostGame_Generic"));
        string restart=journal.ScoreboardPending()!.Value.Id;
        journal.Interrupt("collector_restart");
        Check(journal.ScoreboardPending()==null && (string?)journal.LocalMatch(restart)?["scoreboard"]?["status"]=="cancelled","restart never attaches historical captures to old pending matches");
        await Transport(folder);
    }
    static async Task Transport(string folder)
    {
        string output=Path.Combine(folder,"transport");Directory.CreateDirectory(output);
        await File.WriteAllTextAsync(Path.Combine(output,"status.json"),"{\"protocolVersion\":2,\"runtimeSession\":\"fixture-runtime\"}");
        var request=new ScoreboardCaptureRequest(Guid.NewGuid().ToString("N"),new string('a',64),42,Game(),DateTimeOffset.UtcNow);
        // Unrelated/manual/stale reports must never satisfy this exact request.
        await File.WriteAllTextAsync(Path.Combine(output,"capture-old.json"),"{\"success\":true}");
        var client=new ScoreboardFileCapture(output,TimeSpan.FromSeconds(2));
        var work=client.CaptureAsync(request,default);
        for(int i=0;i<100 && !File.Exists(Path.Combine(output,"request.txt")) && !work.IsCompleted;i++)await Task.Delay(10);
        string command=await File.ReadAllTextAsync(Path.Combine(output,"request.txt"));
        Check(command=="capture "+request.Id+" fixture-runtime" && !work.IsCompleted,"transport includes fresh nonce and runtime, ignores old reports");
        var response=Report(request);response["runtimeSession"]="fixture-runtime";
        string temp=Path.Combine(output,"response.tmp");await File.WriteAllTextAsync(temp,response.ToJsonString());
        File.Move(temp,Path.Combine(output,"capture-"+request.Id+".json"));
        Check((string?)(await work)["requestId"]==request.Id,"transport returns only its matching atomically completed report");
        using var cancel=new CancellationTokenSource();
        var next=request with { Id=Guid.NewGuid().ToString("N") };
        var pending=client.CaptureAsync(next,cancel.Token);cancel.Cancel();
        bool cancelled=false;try{await pending;}catch(OperationCanceledException){cancelled=true;}
        Check(cancelled,"cancellation stops response waiting immediately");
    }
}
