using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SGL.Core;

public static partial class StatisticsNativeCounters
{
    public const string MatchStatsProfile="gf1047-match-counts-v1";
    static readonly Dictionary<string,string> MatchCounterFields=new() {
        ["GameStats.Player.MVP.Match"]="mvps",["GameStats.Player.MVP.Team"]="teamMvps",
        ["GameStats.Player.BestOnTeam"]="bestOnTeam",["GameStats.Player.Teabags"]="teabags",
        ["GameStats.Player.QuickSwapKills"]="quickSwapKills",["GameStats.Medal.PortalSuicideKill"]="portalKills"
    };

    // Kill events may have disjoint weapon contexts; project their match total.
    // Absence never proves zero, including for players who did not win MVP.
    public static JsonObject? ProjectMatchStats(JsonObject? snapshot,string rowId,bool isBot,int? gameTeamId)
    {
        var result=ProjectMatchStatsCore(snapshot,rowId,isBot,gameTeamId,null);
        // Unverified optional kill scopes must not suppress already readable awards.
        foreach(string field in new[]{"quickSwapKills","portalKills"})
        {
            var extra=ProjectMatchStatsCore(snapshot,rowId,isBot,gameTeamId,field);
            if(extra is null)continue;
            if(result is null){result=extra;continue;}
            if(JsonNode.DeepEquals(result["context"],extra["context"]))
                result["counts"]![field]=extra["counts"]![field]!.DeepClone();
        }
        return result;
    }
    static JsonObject? ProjectMatchStatsCore(JsonObject? snapshot,string rowId,bool isBot,int? gameTeamId,string? selected)
    {
        if(isBot || (string?)snapshot?["status"]!="collected" || (string?)snapshot["namesStatus"]!="resolved")return null;
        try
        {
            var rows=snapshot["rows"]!.AsArray().Where(r=>(string?)r?["rowId"]==rowId).ToArray();
            Need(rows.Length==1 && (string?)rows[0]?["status"]=="collected","Ambiguous native match stats row.");
            var entries=rows[0]!["entries"]!.AsArray();Need(entries.Count<=256,"Too many native entries.");
            JsonObject? baseline=null;var counts=new JsonObject();var scopes=new Dictionary<string,HashSet<string>>();
            foreach(var entry in entries)
            {
                if(!MatchCounterFields.TryGetValue((string?)entry?["stat"]??"",out var field))continue;
                if(selected is null ? field is "quickSwapKills" or "portalKills" : field!=selected)continue;
                ulong amount=Unsigned(entry?["value"]);Need(amount<=1_000_000_000_000,"Native match count is too large.");
                bool weaponScoped=field is "quickSwapKills" or "portalKills";
                if(field is "mvps" or "teamMvps" or "bestOnTeam")Need(amount<=1,"Invalid native MVP count.");
                var context=new JsonObject();
                foreach(var pair in entry!["context"]!.AsArray())
                {
                    string? key=(string?)pair?["keyName"],value=(string?)pair?["valueName"];
                    Need(key is not null && ContextFields.TryGetValue(key,out _) && value is {Length:>0 and <=256}
                        && !value.Any(char.IsControl) && Index(pair?["keyNumber"])==0,"Unsupported native match context.");
                    string property=ContextFields[key!];Need((property!="weapon" || weaponScoped) && !context.ContainsKey(property),"Overlapping native match scope.");
                    context[property]=value;
                }
                string scope="match";
                if(context["weapon"] is {} weapon)
                {
                    scope=weapon.GetValue<string>().ToLowerInvariant();
                    Need(Regex.IsMatch(scope,@"\A(?:loadoutitem|dependentloadoutitem):[a-f0-9]{32}\z",RegexOptions.CultureInvariant),"Invalid kill weapon context.");
                    context.Remove("weapon");
                }
                Need(context.Count is >=6 and <=8 && new[]{"team","gameMode","variantCategory","map","mapCategory","faction"}.All(context.ContainsKey),"Incomplete native match context.");
                Need(int.TryParse((string?)context["team"],NumberStyles.None,CultureInfo.InvariantCulture,out int team) && team is >=0 and <=255
                    && (gameTeamId is null || team==gameTeamId),"Native match stats belong to another team.");
                Need(((string?)context["gameMode"])?.StartsWith("PortalWarsGameVariant:GV_",StringComparison.Ordinal)==true
                    && ((string?)context["map"])?.StartsWith("GF1047MapData:",StringComparison.Ordinal)==true,"Unsupported native match identity.");
                if(context.ContainsKey("biome"))Need(((string?)context["gameMode"])?.StartsWith("PortalWarsGameVariant:GV_Hangman_",StringComparison.Ordinal)==true
                    && ((string?)context["map"])?.StartsWith("GF1047MapData:MapData_Hangman",StringComparison.Ordinal)==true
                    && (string?)context["variantCategory"]=="VariantCategory.Hangman" && (string?)context["mapCategory"]=="MapCategory.Hangman","Unsupported match biome.");
                baseline??=(JsonObject)context.DeepClone();Need(JsonNode.DeepEquals(baseline,context),"Native match contexts disagree.");
                if(!scopes.TryGetValue(field,out var seen))scopes[field]=seen=[];
                Need(seen.Count<64 && !seen.Contains(scope) && (seen.Count==0 || scope!="match" && !seen.Contains("match")),"Overlapping native kill contexts.");
                seen.Add(scope);ulong total=(ulong)((long?)counts[field]??0)+amount;
                Need(total<=1_000_000_000_000,"Native match total is too large.");counts[field]=(long)total;
            }
            return counts.Count==0?null:new JsonObject{["profile"]=MatchStatsProfile,["context"]=baseline,["counts"]=counts};
        }
        catch(Exception error)when(error is InvalidDataException or InvalidOperationException or ArgumentException or KeyNotFoundException or NullReferenceException){return null;}
    }
}
