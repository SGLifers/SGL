using System.Text.Json.Nodes;
using SGL.Core;

static class GunGameChecks
{
    public static void Run(Action<bool, string> check)
    {
        var mode = Configuration.New("gun-game");
        string standard = Configuration.Rules(mode)[0].Id, tie = Configuration.Rules(mode)[1].Id;
        var kits = GunGame.Read(mode, standard);
        check(GunGame.Supports(mode) && !GunGame.Supports(Configuration.New("tdm")), "Gun Game visibility");
        check(kits.Count == 25 && GunGame.Name(kits[0]!, false) == "Tempo" && GunGame.Name(kits[^1]!, false) == "Fists", "Stock progression");
        var full = GunGame.AllGuns();
        string[] order = full.Select(k => GunGame.Name(k!, false)).ToArray();
        check(order.Length == 36 && order.Distinct().Count() == 36 && order.Order().SequenceEqual(GunGame.WeaponNames) &&
            order.TakeLast(3).SequenceEqual(["Fubar", "BFB", "Fists"]), "All Guns progression");
        check(JsonNode.DeepEquals(full[^1], kits[^1]), "Fists must use native final stage");
        GunGame.Save(mode, standard, full);
        check(GunGame.Limit(mode, standard) == 36 && GunGame.Limit(mode, tie) == 25 && JsonNode.DeepEquals(GunGame.Read(mode, tie), kits), "Score sync isolated to standard");
        full[0]!["itemsToGrant"]!["unknownGrant"] = "keep";
        GunGame.SetItem(full[0]!, "Fists", false);
        GunGame.SetItem(full[0]!, "None", true);
        check(full[0]!["itemsToGrant"]!.AsObject().Count == 1 && GunGame.Name(GunGame.Read(mode, standard)[0]!, false) == "Tempo", "Read and write isolation");
        GunGame.SetItem(full[0]!, "Pulse", false);
        GunGame.SetItem(full[0]!, "Sticky Grenade", true);
        full.Insert(1, full[0]!.DeepClone());
        var limit = Configuration.Fields.Single(f => (string?)f["id"] == "modeScoreLimit");
        Configuration.Set(mode, limit, "52", standard);
        GunGame.Save(mode, standard, full);
        check(GunGame.Limit(mode, standard) == 52, "Preserve custom manual limit");
        Configuration.Set(mode, Configuration.Fields.Single(f => (string?)f["id"] == "modeScoreLimitEnabled"), "false", tie);
        GunGame.Save(mode, tie, full);
        check(GunGame.Limit(mode, tie) == null, "Preserve disabled limit");
        GunGame.Save(mode, tie, full, true);
        var saved = Configuration.ReadArchive(Modes.Pack(Configuration.Wrapped(mode)));
        var first = GunGame.Read(saved, standard)[0]!;
        check(GunGame.Name(first, false) == "Pulse" && GunGame.Name(first, true) == "Sticky Grenade" &&
            (string?)first["itemsToGrant"]!["unknownGrant"] == "keep" && GunGame.Limit(saved, tie) == 37 &&
            JsonNode.DeepEquals(GunGame.Read(saved, tie), full), "Native archive round trip");
        bool rejected = false;
        try { GunGame.Save(mode, standard, new()); } catch (InvalidDataException) { rejected = true; }
        check(rejected && JsonNode.DeepEquals(GunGame.Read(mode, standard), full), "Reject empty progression before mutation");
    }
}
