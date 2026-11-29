using Microsoft.Data.Sqlite;
using System.Text.Json.Nodes;
using SGL.Core;

static class StatusChecks
{
    static void Check(bool condition,string name){if(!condition)throw new Exception(name);Console.WriteLine("PASS "+name);}
    public static async Task Run(string root,byte[] match)
    {
        string actor="status-user",folder=Path.Combine(root,"Statistics",StatisticsLog.Hash(actor));
        Directory.CreateDirectory(folder);
        string path=Path.Combine(folder,"current.sqlite"),id;
        using(var journal=new StatisticsJournal(path,"collector","generation"))
        {
            journal.Ingest(match,0);id=journal.Next(long.MaxValue)!.Value.Id;
            journal.SaveScoreboard(id,new JsonObject{["status"]="unavailable",["reason"]="Collector missing"});
            journal.Delivery(id,"pending",DateTimeOffset.UtcNow.AddSeconds(30).ToUnixTimeSeconds(),1,"Service unavailable; upload will retry.");
            string checkpoint=journal.Checkpoint().ToJsonString(),body=journal.Next(long.MaxValue)!.Value.Body;
            var status=StatisticsStatus.ReadQueue(root,actor);
            Check(status.Pending==1 && status.Retrying==1 && status.LastMatch?.CaptureState=="unavailable" && status.LastMatch.LogDelivery=="pending","status distinguishes queued retry and missing scoreboard");
            Check(journal.Checkpoint().ToJsonString()==checkpoint && journal.Next(long.MaxValue)!.Value.Body==body,"status inspection does not advance checkpoints or rewrite observations");
            journal.Delivery(id,"received",0,2);
            status=StatisticsStatus.ReadQueue(root,actor);
            Check(status.Processing==1 && status.Retrying==0,"accepted receipt polling is processing, not an upload failure");
            journal.Delivery(id,"auth_blocked",0,3,"Sign in again.");
            Check(StatisticsStatus.ReadQueue(root,actor).Blocked==1,"status identifies authorization-blocked observations");
            journal.ResumeAuthorization();
            Check(StatisticsStatus.ReadQueue(root,actor) is {Pending:1,Blocked:0,Retrying:0},"authorized resume clears the previous authorization warning");
            journal.Delivery(id,"needs_review",0,4);
            Check(StatisticsStatus.ReadQueue(root,actor).Review==1,"service review is not marked published");
            journal.Delivery(id,"published",0,5);
            Check(StatisticsStatus.ReadQueue(root,actor) is {Published:1,Pending:0,Processing:0},"published receipt finalizes the status count");
        }
        Check(StatisticsStatus.ReadQueue(root,null)==StatisticsQueueStatus.Empty && StatisticsStatus.ReadQueue(root,"another-account")==StatisticsQueueStatus.Empty,"signed-out and other-account status do not expose this account's history");
        string legacy=Path.Combine(folder,"legacy.sqlite");
        using(var db=new SqliteConnection("Data Source="+legacy+";Pooling=False"))
        {
            db.Open();using var cmd=db.CreateCommand();cmd.CommandText="CREATE TABLE outbox(id TEXT PRIMARY KEY,body TEXT,state TEXT,attempts INTEGER,next_attempt INTEGER); INSERT INTO outbox VALUES('old','{}','pending',0,0)";cmd.ExecuteNonQuery();
        }
        var before=File.ReadAllBytes(legacy);
        var summary=StatisticsStatus.ReadQueue(root,actor);
        Check(summary.Pending==1 && summary.Published==1 && summary.Unreadable==0 && File.ReadAllBytes(legacy).SequenceEqual(before),"legacy queues remain readable without schema migration during inspection");
        File.WriteAllText(Path.Combine(folder,"broken.sqlite"),"invalid database");
        Check(StatisticsStatus.ReadQueue(root,actor) is {Pending:1,Published:1,Unreadable:1},"an unreadable journal preserves good counts and reports incomplete status");
        string game=Path.Combine(root,"game"),output=Path.Combine(root,"transport"),scripts=Path.Combine(game,"ue4ss","Mods","SGLStatsPoC","Scripts");
        var session=new StatisticsGameSession(42,DateTimeOffset.UtcNow.AddMinutes(-1),"fixture",StatisticsScoreboard.VerifiedGameBuild);
        Check(StatisticsStatus.Collector(null,output,session).State=="folder_missing","readiness requires the configured game installation");
        Directory.CreateDirectory(scripts);Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(game,"ue4ss","UE4SS.dll"),"fixture only; never loaded");
        Check(StatisticsStatus.Collector(game,output,session).State=="missing","missing collector is distinct from installed runtime");
        File.WriteAllText(Path.Combine(scripts,"main.lua"),"-- fixture");
        Check(StatisticsStatus.Collector(game,output,session).State=="disabled","disabled collector is not marked ready");
        File.WriteAllText(Path.Combine(game,"ue4ss","Mods","mods.txt"),"SGLStatsPoC : 1\n");
        Check(StatisticsStatus.Collector(game,output,session).State=="restart_required","old or missing runtime status requires a new game session");
        File.WriteAllText(Path.Combine(output,"status.json"),"{\"ready\":true,\"protocolVersion\":2,\"runtimeSession\":\"fixture-runtime\"}");
        File.WriteAllText(Path.Combine(scripts,"installed-build.lua"),"return {gameExecutableSha256='"+session.ExecutableSha256+"'}");
        Check(StatisticsStatus.Collector(game,output,session).State=="ready" && !File.Exists(Path.Combine(output,"request.txt")),"readiness verifies current runtime and build without requesting capture");
        File.WriteAllText(Path.Combine(output,"status.json"),"{\"ready\":true,\"protocolVersion\":2,\"runtimeSession\":\"fixture-runtime\",\"success\":false}");
        Check(StatisticsStatus.Collector(game,output,session).State=="last_error","a loaded collector's last failure is visible");
        File.WriteAllText(Path.Combine(output,"status.json"),"{\"ready\":true,\"protocolVersion\":2,\"runtimeSession\":\"fixture-runtime\"}");
        File.SetLastWriteTimeUtc(Path.Combine(output,"status.json"),session.StartedAt.UtcDateTime.AddSeconds(-1));
        Check(StatisticsStatus.Collector(game,output,session).State=="restart_required","a previous game's status cannot prove current collector readiness");
        File.SetLastWriteTimeUtc(Path.Combine(output,"status.json"),DateTime.UtcNow);
        File.WriteAllText(Path.Combine(scripts,"installed-build.lua"),"return {}");
        Check(StatisticsStatus.Collector(game,output,session).State=="build_mismatch","outdated installation metadata requires an update");
        session=session with{ExecutableSha256=new string('A',64)};
        File.WriteAllText(Path.Combine(scripts,"installed-build.lua"),session.ExecutableSha256);
        Check(StatisticsStatus.Collector(game,output,session).State=="local_only","unsupported builds are not presented as cloud-ready");
        File.WriteAllText(Path.Combine(output,"status.json"),"malformed");
        Check(StatisticsStatus.Collector(game,output,session).State=="unreadable","malformed runtime status reports uncertainty");
        var collection=new StatisticsCollection(root,"activity","","",Path.Combine(root,"absent.log"),_=>{});
        try
        {
            collection.Start();var deadline=DateTimeOffset.UtcNow.AddSeconds(3);
            while(collection.Activity.Phase=="starting" && DateTimeOffset.UtcNow<deadline)await Task.Delay(10);
            Check(collection.Activity.Phase=="waiting_game","collection activity reports waiting without confusing it with successful capture");
        }
        finally {await collection.DisposeAsync();}
        Check(collection.Activity.Phase=="inactive","stopped collection is explicitly inactive");
    }
}
