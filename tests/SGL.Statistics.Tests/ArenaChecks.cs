using System.Text;
using System.Text.Json.Nodes;
using SGL.Core;

static class ArenaChecks
{
    static void Check(bool ok,string message) {if(!ok)throw new Exception(message);Console.WriteLine("PASS "+message);}
    public static void Run(string folder,string? export)
    {
        string Line(string text)=>"[2026.11.28-23.30.00:000][123]"+text+"\n";
        string Start(string mode)=>Line("LogGF1047Experience: Starting experience load (SERVER): Default__EXP_"+mode+"_C");
        string text=Line("LogLoad: LoadMap: /MAP_HangmanR3/HangmanR3_Main?listen")+Start("PreGame_Hangman")+Start("Hangman")
            +Line("LogNet: Join succeeded: Rénée")+Line("LogGF1047Medal: Awarding MD_Hangman_Top3 to Rénée")
            +Line("LogGF1047Experience: SetExperienceOutcome called:")+"Tag: Experience.Outcome.Winner\nReason:Experience.OutcomeReason.Takedown.TeamWipe\nWinners:\n- Team_5\nScores:\n\n"+Start("PostGame_Generic");
        using var journal=new StatisticsJournal(Path.Combine(folder,"arena.sqlite"),"collector","generation");
        journal.Ingest(Encoding.UTF8.GetBytes(text),0);
        var pending=journal.ScoreboardPending()!.Value;
        Check((string?)pending.Log["mode"]?["family"]=="arena_royale","scoreless Arena terminal boundary arms an automatic postgame capture");
        var request=new ScoreboardCaptureRequest(Guid.NewGuid().ToString("N"),pending.Id,pending.EndOffset,new(42,DateTimeOffset.UtcNow.AddMinutes(-1),"generation",StatisticsScoreboard.VerifiedGameBuild),DateTimeOffset.UtcNow);
        var report=ScoreboardChecks.Report(request);
        report["data"]!["mapAsset"]="/MAP_HangmanR3/HangmanR3_Main";
        report["data"]!["gameState"]="current-game-state";
        report["data"]!["arena"]=new JsonObject{["status"]="resolved",["name"]="OUTSKIRTS",["source"]="voted_zone",["world"]="World /MAP_HangmanR3/HangmanR3_Main.HangmanR3_Main",["gameState"]="current-game-state"};
        var attached=StatisticsScoreboard.Attach(pending.Log,request,report);
        Check(StatisticsScoreboard.SupportsUpload(pending.Log,attached),"verified Arena scoreboards are cloud eligible");
        var cloud=StatisticsScoreboard.UploadObservation(pending.Log,attached);
        Check((string?)cloud["scoreboard"]?["arena"]?["name"]=="OUTSKIRTS" && cloud["scoreboard"]!["arena"]!.AsObject().Count==2,"arena upload keeps only the name and bounded source evidence");
        Check(!cloud.ToJsonString().Contains("current-game-state") && !cloud.ToJsonString().Contains("sourceObject"),"Arena upload excludes raw runtime object references");
        journal.SaveScoreboard(pending.Id,attached,true);
        Check((string?)journal.LocalMatch(pending.Id)?["scoreboard"]?["capture"]?["data"]?["arena"]?["name"]=="OUTSKIRTS","combined local match retains the selected arena with its immutable scoreboard");
        foreach(var mutate in new Action<JsonObject>[] { r=>r["data"]!["arena"]!["world"]="World /Old/Map.Old",r=>r["data"]!["arena"]!["gameState"]="old-game-state",r=>r["data"]!["arena"]!["source"]="guessed",r=>r["data"]!["arena"]!["name"]="bad\nname" })
        {
            var bad=report.DeepClone().AsObject();mutate(bad);bool rejected=false;try {StatisticsScoreboard.Attach(pending.Log,request,bad);}catch(InvalidDataException){rejected=true;}Check(rejected,"Arena metadata requires valid names and the same postgame world/state");
        }
        var unknown=report.DeepClone().AsObject();unknown["data"]!["arena"]=new JsonObject{["status"]="unavailable"};
        var missing=StatisticsScoreboard.UploadObservation(pending.Log,StatisticsScoreboard.Attach(pending.Log,request,unknown));
        Check(missing["scoreboard"]?["arena"]==null,"ambiguous arena metadata preserves combat evidence without inventing a map name");
        Check(StatisticsStatus.Mode("arena_royale")=="Arena Royale" && StatisticsStatus.Map("OUTSKIRTS")=="Outskirts","collection status displays Arena Royale and its readable arena name");
        if(export is not null)File.WriteAllText(export,new JsonArray(pending.Log.DeepClone(),cloud.DeepClone()).ToJsonString());
    }
}
