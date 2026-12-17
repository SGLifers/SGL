using System.Net;
using System.Text.Json.Nodes;
using SGL.Core;

static class HostingChecks
{
    public static async Task Run(Action<bool, string> check)
    {
        void Reject(Action action, string message) { bool failed = false; try { action(); } catch { failed = true; } check(failed, message); }
        var presets = HostingRotation.Defaults();
        check(presets.Count == 2 && presets.ContainsKey("Original") && presets.ContainsKey("Quick Play"), "SpinGate presets missing");
        check(presets["Original"].Gamemodes.Count == 8 && presets["Quick Play"].Gamemodes.Count == 10, "SpinGate gamemode pools changed");
        const string og = "Takedown (OG)";
        foreach (var preset in presets.Values)
        {
            check(preset.Gamemodes.Where(m => m.Contains("Takedown")).SequenceEqual([og]) &&
                preset.MapsFor(og).Length == 6 && preset.MapsFor(og).SequenceEqual(preset.MapLists["Simulation maps"]),
                "Takedown OG must use the six simulation maps");
            var selected = new HostingSpinner(n => n == preset.Gamemodes.Count ? preset.Gamemodes.IndexOf(og) : 0).Spin(preset, [og]);
            check(selected.ModeSelector([og]) == BaseModes.Find("takedown-og").Variant, "A custom Takedown shadowed official OG");
        }
        check(presets["Original"].MapsFor("Big Head Snipers").Contains("!Jump Party Sick"), "Original extra map list missing");
        var quickPlay = presets["Quick Play"];
        const string goliath = "FFA One in the Chamber (Goliath)";
        check(quickPlay.Gamemodes.Contains(goliath) && !quickPlay.Gamemodes.Contains("One in the Chamber") &&
            quickPlay.MapsFor(goliath).SequenceEqual(quickPlay.MapLists["Quick Play maps"]), "Quick Play lost FFA Goliath or its map pool");
        var draw = new HostingSpinner(n => n == quickPlay.Gamemodes.Count ? quickPlay.Gamemodes.IndexOf(goliath) : 0).Spin(quickPlay,[goliath]);
        check(draw.ModeSelector([goliath]) == BaseModes.Find("ffa-one-in-the-chamber-goliath").Variant, "Quick Play drew a custom mode instead of official FFA Goliath");
        var clone = presets["Original"].Copy(); clone.MapLists["Arena maps"].Clear();
        check(presets["Original"].MapLists["Arena maps"].Count == 18, "Preset copy mutated original");
        check(HostingRotation.Read(HostingRotation.Write(presets))["Original"].Gamemodes.SequenceEqual(presets["Original"].Gamemodes), "Rotation persistence changed modes");
        check(HostingRotation.Lines("TDM\r\n\n TDM\nKOTH").SequenceEqual(new[] { "TDM", "KOTH" }), "Rotation text did not normalize unique lines");
        Reject(() => HostingRotation.Read("{}"), "Empty rotation state accepted");
        Reject(() => HostingRotation.Read("{\"bad\":null}"), "Null preset accepted");
        var invalid = presets["Original"].Copy(); invalid.Assignments["missing"] = ["Arena maps"];
        Reject(invalid.Validate, "Dangling rotation assignment accepted");
        check(HostingRotation.CopyModeName("Team Deathmatch") == "Team Deathmatch (1 Round)" && HostingRotation.CopyModeName("Takedown") == "Takedown (OG)", "Game menu copy names changed");
        var spinner = new HostingSpinner(n => 0);
        int factionTurn=0;
        var factionSpinner=new HostingSpinner(n=>n==3?factionTurn++%3:0);
        foreach(string family in new[]{"SWAT","Swat","Team SWAT","Shotty Snipers Team","Team Shotty Snipers"})
        {
            var grouped=new HostingRotation{Gamemodes=[family,"Custom A"],MapLists=new(){["Maps"]=["Map A"]},Assignments=new(){[family]=["Maps"],["Custom A"]=["Maps"]}};
            factionSpinner.Reset();factionTurn=0;var picks=new List<HostingSpin>();
            for(int i=0;i<18;i++)picks.Add(factionSpinner.Spin(grouped));
            check(picks.Count(p=>p.Gamemode==family)==9 && picks.Count(p=>p.Gamemode=="Custom A")==9,"Faction children increased parent selection weight");
            var variants=HostingRotation.FactionModes(family);
            check(variants.Count==3,"Faction group must have exactly three native variants");
            foreach(var variant in variants)
            {
                var chosen=picks.Where(p=>p.Submode==variant).ToArray();
                check(chosen.Length==3,"Faction draw does not give each child one of three equal slots");
                check(chosen.All(p=>p.SelectionName==variant.Name && p.ModeSelector([])==variant.Variant),"Selected faction was lost before native selection");
            }
            var custom=factionSpinner.Spin(new HostingRotation{Gamemodes=[family],MapLists=grouped.MapLists,Assignments=new(){[family]=["Maps"]}},[family]);
            check(custom.Submode==null && custom.ModeSelector([family])==family,"Faction grouping replaced explicitly installed custom rules");
        }
        check(HostingRotation.FactionModes("Team SWAT (Aeros)").Count==0 && HostingRotation.FactionModes("Team Shotty Snipers (Powers)").Count==0,"Explicit faction choices were randomized");
        var recent = new Queue<string>(); var lastMaps = new Dictionary<string, int>();
        var original = presets["Original"];
        for (int turn = 1; turn <= 200; turn++)
        {
            var result = spinner.Spin(original);
            check(!recent.Contains(result.Gamemode), "Spin repeated a recent gamemode");
            recent.Enqueue(result.Gamemode); while (recent.Count > 4) recent.Dequeue();
            check(original.MapsFor(result.Gamemode).Contains(result.Map), "Spin returned an incompatible map");
            lastMaps[result.Map] = turn;
        }
        var narrow = new HostingRotation { Gamemodes = ["A", "B", "C"], MapLists = new() { ["big"] = ["X", "Y", "Z"], ["tiny"] = ["X"] }, Assignments = new() { ["A"] = ["big"], ["B"] = ["tiny"], ["C"] = ["big"] } };
        spinner.Reset();
        for (int i = 0; i < 30; i++) check(spinner.Spin(narrow).Map != null, "Overlapping map cooldown exhausted its pool");
        var none = original.Copy(); none.Assignments.Clear(); Reject(() => spinner.Spin(none), "Unlinked rotation produced a result");
        check(HostingAnnouncements.Code(" ab12cd ") == "AB12CD", "Lobby normalization failed");
        foreach (string code in new[] { "abc", "ABCDE", "ABCDEFG", "ABC-12", "@everyone", "ABC`12", "A\nB123", "X" + new string('A', 32) }) Reject(() => HostingAnnouncements.Code(code), "Invalid six-character lobby code accepted");
        check(HostingAnnouncements.Code("a1b2c3") == "A1B2C3" && HostingAnnouncements.Code("123456") == "123456", "Six-character codes did not normalize");
        check(HostingAnnouncements.LobbyName(" Friday night ") == "Friday night" && HostingAnnouncements.LobbyName("") == "", "Lobby name normalization failed");
        foreach (string name in new[] { new string('x', 81), "one\ntwo", "hidden\u202ename", "one\u2028two" }) Reject(() => HostingAnnouncements.LobbyName(name), "Invalid lobby name accepted");
        foreach (string url in new[] { "http://bot.example", "https://user:secret@bot.example", "https://bot.example/?secret=value", "https://bot.example:444" }) Reject(() => HostingAnnouncements.Endpoint(url), "Unsafe hosting endpoint accepted");
        check(HostingAnnouncements.Gamemode(" SWAT ") == "SWAT" && HostingAnnouncements.Gamemode("") == "", "Gamemode normalization failed");
        foreach (string mode in new[] { new string('x', 121), "one\ntwo", "hidden\u202ename" }) Reject(() => HostingAnnouncements.Gamemode(mode), "Invalid gamemode accepted");
        var handler = new HostHandler();
        var response = await HostingAnnouncements.Announce("https://bot.example/api/", new string('t', 43), "abc123", new string('a', 32), handler: handler, lobbyName: " Friday night ");
        check((string?)response["status"] == "sent" && handler.Path == "/api/announcements", "Announcement route contract changed");
        check(handler.Body!.AsObject().Count == 4 && (string?)handler.Body["action"] == "open" && (string?)handler.Body["code"] == "ABC123" && (string?)handler.Body["lobbyName"] == "Friday night" && handler.Authorization == "Bearer " + new string('t', 43), "Client lost the action/name, sent spoofable identity or omitted authentication");
        handler.Reply = "{\"status\":\"closed\",\"messageId\":\"123456789012345678\",\"lobbyStatus\":\"closed\"}";
        response = await HostingAnnouncements.Announce("https://bot.example", new string('t', 43), "ABC123", new string('b', 32), handler: handler, action: "close");
        check((string?)response["status"] == "closed" && (string?)handler.Body["action"] == "close", "Close Lobby contract changed");
        handler.Reply = "{\"status\":\"sent\"}";
        try { await HostingAnnouncements.Announce("https://bot.example", new string('t', 43), "ABC123", new string('b', 32), handler: handler, action: "close"); check(false, "Close accepted an open response"); }
        catch (IOException) { check(true, "Unconfirmed close rejected"); }
        handler.Reply = "{\"status\":\"updated\",\"announcementId\":\"" + new string('a', 32) + "\"}";
        response = await HostingAnnouncements.Announce("https://bot.example", new string('t', 43), "ABC123", new string('c', 32), handler: handler, action: "update", gamemode: "", announcementId: new string('a', 32), map: " Stadium ");
        check((string?)handler.Body["gamemode"] == "" && (string?)handler.Body["announcementId"] == new string('a',32), "Unset update or announcement identity lost");
        check((string?)handler.Body["map"] == "Stadium", "Map name was lost or not normalized");
        handler.Status = HttpStatusCode.TooManyRequests; handler.Reply = "{\"error\":\"private token value\",\"retryAfter\":60}";
        try { await HostingAnnouncements.Announce("https://bot.example", new string('t', 43), "ABC123", new string('a', 32), handler: handler); check(false, "Rate limit was accepted"); }
        catch (HostingApiException error) { check(error.RetryAfter == 60 && !error.Message.Contains("private token"), "Upstream text leaked or retry delay lost"); }
    }
    sealed class HostHandler : HttpMessageHandler
    {
        public string? Path, Authorization; public JsonNode? Body;
        public HttpStatusCode Status = HttpStatusCode.OK; public string Reply = "{\"status\":\"sent\",\"messageId\":\"123456789012345678\"}";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Path = request.RequestUri!.AbsolutePath; Authorization = request.Headers.Authorization?.ToString(); Body = Json.Read(await request.Content!.ReadAsStringAsync(cancel));
            return new(Status) { Content = new StringContent(Reply) };
        }
    }
}
