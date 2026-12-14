using System.Text.Json.Nodes;
using SGL.Core;

static class NativeMatchStatChecks
{
    static void Check(bool value,string text){if(!value)throw new Exception(text);Console.WriteLine("PASS "+text);}
    public static void Run()
    {
        var fixture=NativeProjectionChecks.Fixture();var entries=fixture["rows"]![0]!["entries"]!.AsArray();
        var head=entries[0]!.DeepClone();head["stat"]="GameStats.Medal.PrecisionKill";head["value"]=3;entries.Add(head);
        foreach(var tag in new[]{"MVP.Match","MVP.Team","BestOnTeam","Teabags"})
        {
            var entry=entries[0]!.DeepClone();entry["stat"]="GameStats.Player."+tag;entry["value"]=tag=="Teabags"?4:1;
            entry["context"]!.AsArray().RemoveAt(6);entries.Add(entry);
        }
        var native=StatisticsNativeCounters.ProjectRow(fixture,"row-0",false,0)!;
        Check((long?)native["weapons"]![0]!["counts"]!["headshotKills"]==3,"headshot kills stay separate from precision hits and assists");
        var match=StatisticsNativeCounters.ProjectMatchStats(fixture,"row-0",false,0)!;
        Check((long?)match["counts"]?["mvps"]==1 && (long?)match["counts"]?["teamMvps"]==1 && (long?)match["counts"]?["teabags"]==4,"match-scoped MVP and teabag values have no invented weapon");
        Check(!match.ToJsonString().Contains("Index")&&!match.ToJsonString().Contains("contextId"),"private native identifiers are omitted from match stats");
        Check(StatisticsNativeCounters.ProjectMatchStats(fixture,"row-0",true,0)==null,"bots cannot become public match stats");
        Check(StatisticsNativeCounters.ProjectMatchStats(fixture,"row-0",false,1)==null,"match-stat team mismatches are rejected");
        entries.Add(entries[^1]!.DeepClone());
        Check(StatisticsNativeCounters.ProjectMatchStats(fixture,"row-0",false,0)==null,"duplicate match scopes cannot inflate teabags");
        Check(StatisticsNativeCounters.ProjectRow(fixture,"row-0",false,0)!=null,"a bad optional match scope does not remove weapon counters");
        entries.RemoveAt(entries.Count-1);entries[^1]!["value"]=0;
        Check((long?)StatisticsNativeCounters.ProjectMatchStats(fixture,"row-0",false,0)?["counts"]?["teabags"]==0,"explicit native zero remains zero");
        entries.RemoveAt(entries.Count-1);
        Check(StatisticsNativeCounters.ProjectMatchStats(fixture,"row-0",false,0)?["counts"]?["teabags"]==null,"missing teabags remain unknown");
        entries[^1]!["value"]=2;
        Check(StatisticsNativeCounters.ProjectMatchStats(fixture,"row-0",false,0)==null,"multiple MVPs in one player match are rejected");
        var kills=NativeProjectionChecks.Fixture();var killEntries=kills["rows"]![0]!["entries"]!.AsArray();
        var quick=killEntries[0]!.DeepClone();quick["stat"]="GameStats.Player.QuickSwapKills";quick["value"]=2;killEntries.Add(quick);
        var second=quick.DeepClone();second["value"]=3;second["context"]![6]!["valueName"]="loadoutitem:"+new string('a',32);killEntries.Add(second);
        var portal=quick.DeepClone();portal["stat"]="GameStats.Medal.PortalSuicideKill";portal["context"]!.AsArray().RemoveAt(6);portal["value"]=1;killEntries.Add(portal);
        var projected=StatisticsNativeCounters.ProjectMatchStats(kills,"row-0",false,0)!;
        Check((long?)projected["counts"]?["quickSwapKills"]==5 && (long?)projected["counts"]?["portalKills"]==1,"quick-swap weapon contexts sum once and portal death kills remain separate");
        Check(!projected.ToJsonString().Contains("weapon"),"match kill totals omit weapon identifiers and runtime indices");
        killEntries.Add(second.DeepClone());
        var ambiguous=StatisticsNativeCounters.ProjectMatchStats(kills,"row-0",false,0);
        Check(ambiguous?["counts"]?["quickSwapKills"]==null && (long?)ambiguous?["counts"]?["portalKills"]==1,"duplicate weapon kill contexts cannot inflate totals or suppress independent portal stats");
        killEntries.RemoveAt(killEntries.Count-1);
        var overlap=quick.DeepClone();overlap["context"]!.AsArray().RemoveAt(6);killEntries.Add(overlap);
        Check(StatisticsNativeCounters.ProjectMatchStats(kills,"row-0",false,0)?["counts"]?["quickSwapKills"]==null,"aggregate and weapon-specific kill contexts cannot be added together");
        killEntries.RemoveAt(killEntries.Count-1);portal["value"]=0;
        Check((long?)StatisticsNativeCounters.ProjectMatchStats(kills,"row-0",false,0)?["counts"]?["portalKills"]==0,"explicit zero portal kills remains known zero");
        Check(StatisticsNativeCounters.ProjectRow(kills,"row-0",false,0)!=null,"new kill extensions do not suppress original weapon counters");
    }
}
