using SGL.Core;
using System.Text.Json.Nodes;

static class BaseChangeChecks
{
    public static void Run(Action<bool, string> check)
    {
        JsonObject Field(string id) => Configuration.Fields.Single(f => (string?)f["id"] == id);
        JsonNode? Read(JsonObject mode, string id, int phase = 0) =>
            Configuration.Value(mode, Field(id), Configuration.Rules(mode)[phase].Id);
        var source = Configuration.New("koth");
        source["Options"]!["CustomName"] = "My rules";
        var rules = Configuration.Rules(source);
        Configuration.Set(source, Field("health"), "57", rules[0].Id);
        Configuration.Set(source, Field("health"), "89", rules[1].Id);
        Configuration.Set(source, Field("modePointsOnCapture"), "3", rules[0].Id);
        Configuration.Set(source, Field("infiniteReserves"), "true", rules[0].Id);
        string[] items = Enumerable.Range(0,3).Select(i => (string)Configuration.Catalog[i==2?"equipment":"weapons"]![0]!["id"]!).ToArray();
        Configuration.SetLoadout(source,items,rules[0].Id);
        var before=Json.Canonical(source);
        var change=BaseModeChange.Preview(source,"tdm");
        var next=change.Payload;
        check(Json.Canonical(source)==before,"Preview mutated the source");
        check(Configuration.Name(next)=="My rules" && BaseModeChange.Identify(next)?.Id=="tdm","Lost name or target base");
        check((double)Read(next,"health")! == 57 && (double)Read(next,"health",1)! == 89,"Rule phase values crossed");
        check((bool)Read(next,"infiniteReserves")! && !(bool)Read(next,"weaponDrops")!,"Ammo dependency broken");
        check(Configuration.Loadout(next,Configuration.Rules(next)[0].Id)!.SequenceEqual(items),"Loadout lost");
        check(Read(next,"modePointsOnCapture")==null && change.Changes.Any(c=>c.Edited && !c.Kept && c.Label.Contains("Points on Capture",StringComparison.OrdinalIgnoreCase)),"Objective reset missing");
        check(change.Changes.Any(c=>c.Edited && c.Kept && c.Before=="57"),"Kept edits missing");
        var gun=BaseModeChange.Preview(source,"gun-game");
        check(gun.Changes.Any(c=>c.Label=="Starting loadout" && c.Edited && !c.Kept),"Gun Game loadout conflict not explained");
        var phase=Configuration.Rules(gun.Payload)[0];
        GunGame.Save(gun.Payload,phase.Id,GunGame.AllGuns());
        var removed=BaseModeChange.Preview(gun.Payload,"koth");
        check(removed.Changes.Any(c=>c.Edited && !c.Kept && c.Label.Contains("progression")),"Gun Game stage reset missing");
        check(!Configuration.Contexts(removed.Payload).Any(c=>c.ContainsKey(GunGame.Option)),"Stage data leaked");
        foreach(var basis in BaseModes.All)
        {
            var destination = basis.Id=="tdm" ? "koth" : "tdm";
            var defaults=Configuration.New(destination);
            var from=Configuration.New(basis.Id);
            var result=BaseModeChange.Preview(from,destination);
            check(JsonNode.DeepEquals(result.Payload["Options"]!["OptionMap"],defaults["Options"]!["OptionMap"]),"Source defaults leaked from "+basis.Id);
            check(!result.Changes.Any(c=>c.Edited),"Invented an edit for "+basis.Id);
            var migrated=BaseModeChange.Preview(source,basis.Id=="koth"?"tdm":basis.Id);
            Modes.Validate(Configuration.Wrapped(migrated.Payload));
            check(Json.Canonical(source)==before,"Changing to "+basis.Id+" altered the source");
        }
    }
}
