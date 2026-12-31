using System.Text;
using System.Text.Json.Nodes;
using SGL.Core;

static void Check(bool value, string name) { if (!value) throw new Exception(name); Console.WriteLine("PASS " + name); }
static string Line(int second, string value) => $"[2026.11.26-12.00.{second:00}:000][  1]{value}\n";
static string Start(int second = 0, string mode = "Domination", string role = "SERVER") => Line(second, $"LogGF1047Experience: Starting experience load ({role}): Default__EXP_{mode}_C");
static string Outcome(int second = 3) => Line(second, "LogGF1047Experience: SetExperienceOutcome called:") + "Tag: Experience.Outcome.Winner\nReason: TimeLimit\nWinners:\n- Team_0\nScores:\nTeam_0 = 7\nRénée = 1200\nTeam_1 = 4\nOther = 900\n";
static string MatchText() => Line(0, "LogLoad: LoadMap: /Game/Maps/Abyss?listen") + Start(1) + Line(2, "LogGF1047Medal: Awarding MD_Defender to Rénée") + Outcome() + Start(4, "PostGame_Generic");
static List<JsonObject> Parse(string text)
{
    var parser = new StatisticsLog("collector", "generation");
    var results = new List<JsonObject>();
    long offset = 0;
    foreach (string line in text.Split('\n'))
    {
        results.AddRange(parser.Line(line, offset));
        offset += Encoding.UTF8.GetByteCount(line) + 1;
    }
    return results;
}
static string Connect(int t, string name, int key) =>
    Line(t, $"LogNet: Login request: ?Name={name}?more userId: Epic:{key} (EOS=[private])") +
    Line(t, $"LogNet: Join request: /MainMenu?Name={name}?more") +
    Line(t, $"LogNet: Join succeeded: {name}");
static string Leave(int t, int key, bool removal = false) =>
    Line(t, "LogNet: " + (removal ? "UNetDriver::RemoveClientConnection - Removed address" : "UNetConnection::Close:") +
        $" [UNetConnection] IsServer: YES, PC: Player, UniqueId: Epic:{key} (EOS=[private])");
static JsonNode? Presence(JsonObject log, string name) =>
    log["participants"]!.AsArray().Single(p => (string?)p!["displayName"] == name)!["participation"];
var lobby = Line(0, "LogLoad: LoadMap: /Game/Maps/Abyss?listen") + Connect(1, "Other", 4) + Start(5);
var finish = Outcome(25) + Leave(26, 4) + Start(30, "PostGame_Generic");
var tracked = Parse(lobby + Connect(6,"Rénée",2) + Leave(10,2,true) + finish).Single();
Check((long)tracked["playDurationMs"]! == 20000 &&
    (bool?)Presence(tracked,"Other")?["presentEntireMatch"] == true &&
    (long)Presence(tracked,"Other")!["events"]![0]!["offsetMs"]! == -4000,
    "pregame join covers gameplay, post-result exit is excluded");
var latePlayer = Presence(tracked,"Rénée")!;
Check((bool?)latePlayer["presentEntireMatch"] == false && (long)latePlayer["events"]![0]!["offsetMs"]! == 1000 &&
    (string?)latePlayer["events"]![1]!["type"] == "leave" && (long)latePlayer["events"]![1]!["offsetMs"]! == 5000,
    "late join and removal without normal close");
Check(!new[] {"Epic:", "private", "EOS=", "salt", "connections"}.Any(tracked.ToJsonString().Contains),
    "connection identifiers stay out of the observation");
var rejoined = Parse(lobby + Outcome(8) + Start(9,"Intermission_Generic") + Leave(10,4) + Leave(10,4,true) +
    Connect(11,"Other",4) + Start(12) + finish).Single();
Check((bool?)Presence(rejoined,"Other")?["presentEntireMatch"] == false &&
    Presence(rejoined,"Other")!["events"]!.AsArray().Count == 3, "intermission leave and reconnect counted once");
var collision = Parse(lobby + Connect(6,"Other",3) + finish).Single();
Check(Presence(collision,"Other")?["presentEntireMatch"] == null, "same name on two connections has unknown presence");
Check(Parse(lobby + Start(10,"PreGame_Generic")).Single()["playDurationMs"] == null,"incomplete match has no presence conclusions");
var result = Parse(MatchText()).Single();
Check(Presence(result,"Other") == null,"no network evidence does not imply a full match");
Check((string?)result["completion"] == "complete", "natural complete match");
Check((string?)result["mode"]?["family"] == "domination", "mode from experience");
Check(!result.ToJsonString().Contains("kills"), "raw score never becomes kills");
var timedTieOutcome = Line(3,"LogGF1047Experience: SetExperienceOutcome called:")
    + "Tag: Experience.Outcome.Tie.AllParticipants\nReason:Experience.OutcomeReason.Timeout.Normal\nWinners:\n- Team_0\n- Team_1\nScores:\nTeam_1 = 0\nExample Player = 0\nTeam_0 = 0\n";
var timedTieText = Line(0,"LogLoad: LoadMap: /Game/Maps/Abyss?listen") + Start(1,"Deathmatch") + timedTieOutcome + Start(4,"PostGame_Generic");
var timedTie = Parse(timedTieText).Single();
Check((string?)timedTie["completion"] == "complete" && (string?)timedTie["rounds"]![0]!["outcome"] == "Experience.Outcome.Tie.AllParticipants", "natural timed team tie completes without rewriting the native tag");
Check((string?)Parse(timedTieText.Replace("Team_1 = 0","Team_1 = 1")).Single()["completion"] == "incomplete", "unequal team scores cannot validate an all-participants tie");
Check((string?)Parse(timedTieText.Replace("- Team_1\n", "- Team_0\n")).Single()["completion"] == "incomplete", "duplicate tie winner cannot hide a missing team");
Check((string?)Parse(timedTieText.Replace("- Team_1\n", "- Team_9\n")).Single()["completion"] == "incomplete", "tie requires every winning team to occur in scores");
Check((string?)Parse(timedTieText.Replace("Experience.OutcomeReason.Timeout.Normal", "Future.Unknown")).Single()["completion"] == "incomplete", "unverified tie reason remains incomplete");
Check((string?)Parse(timedTieText.Replace("EXP_PostGame_Generic_C", "EXP_PreGame_Generic_C")).Single()["completion"] == "incomplete", "tie cannot complete at pregame instead of postgame");
Check((string?)Parse(timedTieText.Replace("(SERVER)", "(CLIENT)")).Single()["completion"] == "incomplete", "client timed tie cannot establish host completion");
var timedTieRequest = new ScoreboardCaptureRequest(Guid.NewGuid().ToString("N"),(string)timedTie["observationId"]!,0,new(42,DateTimeOffset.UtcNow.AddMinutes(-1),"generation",StatisticsScoreboard.VerifiedGameBuild),DateTimeOffset.UtcNow);
var timedTieAttachment = StatisticsScoreboard.Attach(timedTie,timedTieRequest,ScoreboardChecks.Report(timedTieRequest));
Check((string?)timedTieAttachment["status"] == "attached" && StatisticsScoreboard.SupportsUpload(timedTie,timedTieAttachment), "validated timed tie supports capture and the updated cloud outcome contract");
Check((string?)result["clockStatus"] == "unverified" && result["endedAt"] == null, "unverified log clock remains explicit");
Check(result["medals"]!.AsArray().Count == 1 && result["medals"]![0]!["participantId"] != null, "medal unambiguously linked");
Check((string?)Parse(Start(mode: "Deathmatch") + Outcome() + Start(4, "PostGame_Generic")).Single()["mode"]?["family"] == "deathmatch", "deathmatch family without guessing variant");
var takedown = Parse(Start(mode: "Deathmatch") + Outcome().Replace("Reason: TimeLimit", "Reason:Experience.OutcomeReason.Takedown.TeamWipe") + Start(4, "PostGame_Generic")).Single();
Check((string?)takedown["mode"]?["family"] == "takedown" && (string?)takedown["rounds"]?[0]?["reason"] == "Experience.OutcomeReason.Takedown.TeamWipe", "real no-space Takedown outcome identifies mode");
Check(takedown["modeEvidence"]!.AsArray().Single()!.GetValue<string>() == "Deathmatch", "original experience retained as evidence");
Check((string?)Parse(Start(mode: "FutureUnknown") + Outcome() + Start(4, "PostGame_Generic")).Single()["mode"]?["family"] == "unknown", "unrecognized experience stays unknown");
var hotzone = Parse(Line(0,"LogLoad: LoadMap: /MAP_Fracture/MultiTeam_Fracture?listen") + Start(1,"MultiteamHotzone") + Outcome() + Start(4,"PostGame_Generic")).Single();
Check((string?)hotzone["mode"]?["family"] == "multiteam_hotzone" && (string?)hotzone["completion"] == "complete", "explicit multi-team Hotzone has its own completed match family");
Check(StatisticsStatus.Mode("multiteam_hotzone") == "Multi-team Hotzone" && StatisticsStatus.Map((string)hotzone["map"]!) == "Fracture", "multi-team Hotzone status uses readable mode and map names");
var hotzoneRequest = new ScoreboardCaptureRequest(Guid.NewGuid().ToString("N"),(string)hotzone["observationId"]!,0,new(42,DateTimeOffset.UtcNow.AddMinutes(-1),"generation",StatisticsScoreboard.VerifiedGameBuild),DateTimeOffset.UtcNow);
var hotzoneReport = ScoreboardChecks.Report(hotzoneRequest);
hotzoneReport["data"]!["mapAsset"] = hotzone["map"]!.DeepClone();
var hotzoneTeams = hotzoneReport["data"]!["boards"]![0]!["teams"]!.AsArray();
var hotzoneExtra = hotzoneTeams[0]!.DeepClone().AsObject();
hotzoneExtra["index"] = 6;
foreach(var row in hotzoneExtra["players"]!.AsArray()) { row!["rowId"] = "extra-" + (string)row["rowId"]!; row["sourceObject"] = "extra-" + (string)row["sourceObject"]!; }
hotzoneTeams.Add(hotzoneExtra); hotzoneReport["data"]!["playerCount"] = 4;
var hotzoneAttachment = StatisticsScoreboard.Attach(hotzone,hotzoneRequest,hotzoneReport);
Check(StatisticsScoreboard.SupportsUpload(hotzone,hotzoneAttachment) && StatisticsScoreboard.UploadObservation(hotzone,hotzoneAttachment)["scoreboard"]!["rows"]!.AsArray().Count == 4, "multi-team Hotzone capture accepts higher team indices and queues sanitized native evidence");
var arenaOutcome = Line(3,"LogGF1047Experience: SetExperienceOutcome called:") + "Tag: Experience.Outcome.Winner\nReason:Experience.OutcomeReason.Takedown.TeamWipe\nWinners:\n  - Team_5\nScores:\n\n";
var arenaText = Start(mode:"PreGame_Hangman") + Start(1,"Hangman") + Line(2,"LogGF1047Medal: Awarding MD_Takedown_TeamWipe to Rénée") + arenaOutcome + Start(4,"PostGame_Generic");
var arena = Parse(arenaText).Single();
Check((string?)arena["mode"]?["family"] == "arena_royale" && (string?)arena["completion"] == "complete", "explicit Hangman supports scoreless winner outcomes without becoming Takedown");
Check(arena["rounds"]![0]!["scores"]!.AsArray().Count == 0 && !arena["modeEvidence"]!.AsArray().Any(v => (string?)v=="PreGame_Hangman"), "Arena pregame is excluded and missing numeric scores are retained as missing");
Check((string?)Parse(arenaText.Replace("EXP_Hangman_C","EXP_Deathmatch_C")).Single()["completion"] == "incomplete", "scoreless completion is exclusive to explicit Arena Royale");
Check((string?)Parse(arenaText.Replace("- Team_5","- UnknownWinner")).Single()["completion"] == "incomplete", "Arena scoreless completion requires a valid winning-team identifier");
Check((string?)Parse(Start(mode:"Hangman") + Start(1,"KOTH") + arenaOutcome + Start(4,"PostGame_Generic")).Single()["completion"] == "incomplete", "conflicting Arena mode evidence cannot relax outcome validation");
Check((string?)Parse(Start(mode: "KOTH") + Outcome().Replace("Reason: TimeLimit", "Reason:Experience.OutcomeReason.Takedown.TeamWipe") + Start(4, "PostGame_Generic")).Single()["mode"]?["family"] == "unknown", "conflicting mode facts stay unknown");
Check((string?)Parse(Start() + Start(4, "PostGame_Generic")).Single()["completion"] == "incomplete", "missing outcome");
Check((string?)Parse(Start() + Start(2, role: "CLIENT") + Outcome() + Start(4, "PostGame_Generic", role: "CLIENT")).Single()["completion"] == "incomplete", "host authority loss");
var multi = Parse(Start(mode: "Takedown") + Outcome() + Start(4, "Intermission_Generic") + Start(5, "Takedown") + Outcome(7) + Start(9, "PostGame_Generic"));
Check(multi.Count == 1 && multi[0]["rounds"]!.AsArray().Count == 2, "rounds remain one match");
Check((string?)Parse(Start() + Outcome() + Start(4, "Intermission_Generic") + Start(5) + Start(6, "PostGame_Generic")).Single()["completion"] == "incomplete", "manual end with earlier outcomes");
Check(Parse(Start() + Line(2, "LogChat: LogGF1047Medal: Awarding MD_Fake to Guest") + Outcome() + Start(4, "PostGame_Generic")).Single()["medals"]!.AsArray().Count == 0, "quoted chat not event");
string duplicate = MatchText().Replace("Other = 900", "Rénée = 900");
var dup = Parse(duplicate).Single();
Check(dup["medals"]![0]!["participantId"] == null, "duplicate names unlinked");
var roster = Parse(Line(0, "LogNet: Join succeeded: Departed") + MatchText() + Start(5) + Outcome(7) + Start(9, "PostGame_Generic"));
Check(roster.Count == 2 && !roster[1]["participants"]!.AsArray().Any(p => (string?)p!["displayName"] == "Departed"), "prior match join does not create later participation");
string directory = Path.Combine(Path.GetTempPath(), "sgl-stats-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
try
{
    byte[] bytes = Encoding.UTF8.GetBytes(MatchText());
    string database = Path.Combine(directory, "journal.sqlite");
    using (var journal = new StatisticsJournal(database, "collector", "generation"))
        for (int i = 0; i < bytes.Length; i++)
            journal.Ingest([bytes[i]], i);
    string sealedBody;
    using (var journal = StatisticsJournal.OpenExisting(database))
    {
        var queued = journal.Next(long.MaxValue)!.Value;
        sealedBody = queued.Body;
        Check((long)journal.Checkpoint()["offset"]! == bytes.Length, "cursor survives restart");
        Check(queued.Body == result.ToJsonString(), "fragmented UTF8 matches whole parser");
        bool refused = false;
        try
        {
            journal.Ingest(bytes, 0);
        }
        catch (InvalidDataException) { refused = true; }
        Check(refused, "overlap rejected");
        journal.Delivery(queued.Id, "received", 0, 1);
        Check(journal.Next(1)!.Value.Body == sealedBody, "retry exact immutable bytes");
        journal.Delivery(queued.Id, "published", 0, 2);
        Check(journal.Next(long.MaxValue) == null, "published result not resent");
    }
    string invalid = Path.Combine(directory, "invalid.sqlite");
    using (var fair = new StatisticsJournal(Path.Combine(directory,"fair-queue.sqlite"),"collector","fair"))
    {
        byte[] several=Encoding.UTF8.GetBytes(MatchText()+MatchText()+MatchText());
        fair.Ingest(several,0);
        var first=fair.Next(100)!.Value;
        fair.Delivery(first.Id,"received",50,100);
        var second=fair.Next(100)!.Value;
        Check(second.Id!=first.Id && second.State=="pending","unsent match overtakes repeatedly polled older receipt");
        fair.Delivery(second.Id,"received",60,1);
        var third=fair.Next(100)!.Value;
        Check(third.Id!=first.Id && third.Id!=second.Id,"all untouched uploads receive a turn");
        fair.Delivery(third.Id,"received",70,1);
        Check(fair.Next(100)!.Value.Id==first.Id,"receipt polling resumes in earliest-due order after uploads");
        fair.Delivery(first.Id,"received",110,101);
        Check(fair.Next(100)!.Value.Id==second.Id,"new receipt polling schedule rotates behind other due entries");
        Check(fair.Next(49)==null,"future scheduled receipts are not retried early");
    }
    using (var j = new StatisticsJournal(invalid, "c", "g"))
    {
        bool refused = false;
        try
        {
            j.Ingest([255, 10], 0);
        }
        catch (DecoderFallbackException) { refused = true; }
        Check(refused && (long)j.Checkpoint()["offset"]! == 0, "invalid UTF8 rolls back checkpoint");
    }
    string deliveryDirectory = Path.Combine(directory, "delivery");
    Directory.CreateDirectory(deliveryDirectory);
    string deliveryDb = Path.Combine(deliveryDirectory, "queue.sqlite");
    using (var j = new StatisticsJournal(deliveryDb, "collector", "delivery"))
        j.Ingest(bytes, 0);
    string oid, bodyText;
    using (var j = StatisticsJournal.OpenExisting(deliveryDb))
    {
        var next = j.Next(long.MaxValue)!.Value;
        oid = next.Id;
        bodyText = next.Body;
    }
    var fake = new StatsTransport();
    await using (var delivery = new StatisticsCollection(directory, "actor", "token", "https://stats.example.test", Path.Combine(directory, "unused.log"), _ => { }, fake))
    {
        fake.Status = System.Net.HttpStatusCode.ServiceUnavailable;
        await delivery.Upload(deliveryDirectory, default);
        Check(fake.Bodies.Single() == bodyText && fake.Keys.Single() == oid, "upload uses sealed body and idempotency key");
        using (var j = StatisticsJournal.OpenExisting(deliveryDb))
        {
            Check(j.Next(long.MaxValue)!.Value.State == "pending", "server failure retains pending result");
            j.Delivery(oid, "pending", 0, 1);
        }
        fake.Status = System.Net.HttpStatusCode.Accepted;
        fake.ReceiptId = oid;
        fake.ReceiptStatus = "received";
        await delivery.Upload(deliveryDirectory, default);
        using (var j = StatisticsJournal.OpenExisting(deliveryDb))
        {
            Check(j.Next(long.MaxValue)!.Value.State == "received", "202 waits for publication");
            j.Delivery(oid, "received", 0, 2);
        }
        fake.ReceiptStatus = "published";
        await delivery.Upload(deliveryDirectory, default);
        using (var j = StatisticsJournal.OpenExisting(deliveryDb))
            Check(j.Next(long.MaxValue) == null && fake.Methods.Last() == "GET", "receipt poll finalizes published result");
        using (var j = StatisticsJournal.OpenExisting(deliveryDb))
            j.Delivery(oid, "pending", 0, 3);
        fake.Status = System.Net.HttpStatusCode.Unauthorized;
        await delivery.Upload(deliveryDirectory, default);
        using (var j = StatisticsJournal.OpenExisting(deliveryDb))
        {
            Check(j.Next(long.MaxValue) == null, "authorization failure blocks automatic retry");
            j.ResumeAuthorization();
            Check(j.Next(1)!.Value.Body == bodyText, "new authorized session retains exact body");
        }
        fake.Status = System.Net.HttpStatusCode.Accepted;
        fake.ReceiptId = "wrong";
        await delivery.Upload(deliveryDirectory, default);
        using (var j = StatisticsJournal.OpenExisting(deliveryDb))
        {
            Check(j.Next(long.MaxValue)!.Value.State == "pending", "mismatched receipt never acknowledges observation");
            j.Delivery(oid, "pending", 0, 5);
        }
        fake.Status = System.Net.HttpStatusCode.Redirect;
        await delivery.Upload(deliveryDirectory, default);
        using (var j = StatisticsJournal.OpenExisting(deliveryDb))
            Check(j.Next(long.MaxValue) == null, "redirect is rejected without a second request");
    }
    if (args.Length > 0)
        File.WriteAllText(args[0], new JsonArray(result.DeepClone()).ToJsonString());
    using (var tieJournal = new StatisticsJournal(Path.Combine(directory,"timed-tie.sqlite"),"collector","generation"))
    {
        var tieBytes = Encoding.UTF8.GetBytes(timedTieText);
        int split = timedTieText.IndexOf("EXP_PostGame_Generic_C",StringComparison.Ordinal);
        tieJournal.Ingest(tieBytes[..split],0);
        Check(tieJournal.ScoreboardPending() is null,"timed tie waits for the complete authoritative postgame line");
        tieJournal.Ingest(tieBytes[split..],split);
        var pendingTie = tieJournal.ScoreboardPending();
        Check(pendingTie is not null && (string?)pendingTie.Value.Log["rounds"]?[0]?["outcome"] == "Experience.Outcome.Tie.AllParticipants",
            "real-format timed tie arms automatic scoreboard capture through fragmented journal ingestion");
    }
    NativeCounterChecks.Run();
    NativeProjectionChecks.Run();
    NativeMatchStatChecks.Run();
    await NativeProjectionChecks.Transport(Path.Combine(directory,"names"));
    await ScoreboardChecks.Run(Path.Combine(directory,"scoreboards"),args.Length>1?args[1]:null);
    await StatusChecks.Run(Path.Combine(directory,"status"),bytes);
    ArenaChecks.Run(Path.Combine(directory,"arena"),args.Length>2?args[2]:null);
}
finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(directory, true); }

sealed class StatsTransport : HttpMessageHandler
{
    public System.Net.HttpStatusCode Status = System.Net.HttpStatusCode.Accepted;
    public string ReceiptId = "", ReceiptStatus = "received";
    public List<string> Bodies = new(), Keys = new(), Methods = new();
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Methods.Add(request.Method.Method);
        Keys.Add(request.Headers.GetValues("Idempotency-Key").Single());
        if (request.Content != null)
            Bodies.Add(await request.Content.ReadAsStringAsync(cancellationToken));
        return new HttpResponseMessage(Status) { Content = new StringContent(new JsonObject { ["id"] = ReceiptId, ["status"] = ReceiptStatus }.ToJsonString()) };
    }
}
