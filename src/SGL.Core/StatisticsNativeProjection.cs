using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
namespace SGL.Core;

public static partial class StatisticsNativeCounters
{
    public const string NamesProfile="native-context-names-v1", WireProfile="gf1047-weapon-counts-v1";
    static readonly Dictionary<string,string> CounterFields=new() {
        ["GameStats.Player.Assists"]="assists",["GameStats.Player.ShotsFired"]="shotsFired",
        ["GameStats.Player.Hits"]="hits",["GameStats.Player.PrecisionHits"]="precisionHits",
        ["GameStats.Player.Reloads"]="reloads",["GameStats.Player.PortalsFired"]="portalsFired",
        ["GameStats.Player.PortalsPlaced"]="portalsPlaced",["GameStats.Medal.PrecisionKill"]="headshotKills",["GameStats.Player.Kills"]="kills"
    };
    static readonly Dictionary<string,string> ContextFields=new() {
        ["GameStatsContext.Player.Team"]="team",["GameStatsContext.Player.Platform"]="platform",
        ["GameStatsContext.Match.GameMode"]="gameMode",["GameStatsContext.Match.VariantCategory"]="variantCategory",
        ["GameStatsContext.Match.Map"]="map",["GameStatsContext.Match.MapCategory"]="mapCategory",
        ["GameStatsContext.Event.Weapon"]="weapon",["GameStatsContext.Player.Faction"]="faction",
        ["GameStatsContext.Player.Biome"]="biome"
    };
    static string NameKey(JsonNode? index,JsonNode? number)=>Index(index).ToString(CultureInfo.InvariantCulture)+":"+Index(number).ToString(CultureInfo.InvariantCulture);
    public static JsonArray NameRequests(JsonObject snapshot)
    {
        var names=new SortedDictionary<string,JsonNode>(StringComparer.Ordinal);
        foreach(var row in snapshot["rows"]?.AsArray()??[])
            foreach(var entry in row?["entries"]?.AsArray()??[])
                foreach(var pair in entry?["context"]?.AsArray()??[])
                    foreach(string prefix in new[]{"key","value"})
                    {
                        string key=NameKey(pair?[prefix+"Index"],pair?[prefix+"Number"]);
                        names.TryAdd(key,new JsonObject{["index"]=Index(pair?[prefix+"Index"]),["number"]=Index(pair?[prefix+"Number"])});
                    }
        Need(names.Count<=1024,"Too many native context names.");
        return new JsonArray(names.Values.ToArray());
    }
    public static void ResolveNames(JsonObject snapshot,JsonArray requested,JsonArray resolved)
    {
        var expected=requested.Select(n=>NameKey(n?["index"],n?["number"])).ToHashSet(StringComparer.Ordinal);
        var names=new Dictionary<string,string>(StringComparer.Ordinal);
        Need(resolved.Count==expected.Count,"Native context name count mismatch.");
        foreach(var entry in resolved)
        {
            string key=NameKey(entry?["index"],entry?["number"]);string? text=(string?)entry?["text"];
            Need(expected.Contains(key) && text is {Length:>0 and <=256} && !text.Any(char.IsControl) && names.TryAdd(key,text),"Invalid native context name response.");
        }
        foreach(var row in snapshot["rows"]?.AsArray()??[])
            foreach(var entry in row?["entries"]?.AsArray()??[])
                foreach(var pair in entry?["context"]?.AsArray()??[])
                {
                    pair!["keyName"]=names[NameKey(pair["keyIndex"],pair["keyNumber"])];
                    pair["valueName"]=names[NameKey(pair["valueIndex"],pair["valueNumber"])];
                }
        snapshot["namesStatus"]="resolved";
    }
    public static JsonObject? ProjectRow(JsonObject? snapshot,string rowId,bool isBot,int? gameTeamId)
    {
        if(isBot || (string?)snapshot?["status"]!="collected" || (string?)snapshot["namesStatus"]!="resolved")return null;
        try
        {
            var matches=snapshot["rows"]!.AsArray().Where(r=>(string?)r?["rowId"]==rowId).ToArray();
            Need(matches.Length==1 && (string?)matches[0]?["status"]=="collected","Native counter row is ambiguous.");
            var entries=matches[0]!["entries"]!.AsArray();Need(entries.Count is >0 and <=256,"Invalid native entry count.");
            JsonObject? baseline=null;var weapons=new SortedDictionary<string,JsonObject>(StringComparer.Ordinal);
            var totals=new Dictionary<string,ulong>(StringComparer.Ordinal);
            foreach(var entry in entries)
            {
                if(!CounterFields.TryGetValue((string?)entry?["stat"]??"",out var field)){Need(MatchCounterFields.ContainsKey((string?)entry?["stat"]??""),"Unknown native counter.");continue;}
                ulong amount=Unsigned(entry?["value"]);Need(amount<=1_000_000_000_000,"Native count is too large.");
                var context=new JsonObject();
                foreach(var pair in entry!["context"]!.AsArray())
                {
                    string? key=(string?)pair?["keyName"],value=(string?)pair?["valueName"];
                    Need(key is not null && ContextFields.TryGetValue(key,out _) && value is {Length:>0 and <=256}
                        && !value.Any(char.IsControl) && Index(pair?["keyNumber"])==0,"Unsupported native context.");
                    string property=ContextFields[key!];Need(!context.ContainsKey(property),"Duplicate named context.");context[property]=value;
                }
                Need(context.Count is >=7 and <=9 && new[]{"team","gameMode","variantCategory","map","mapCategory","faction","weapon"}.All(context.ContainsKey),"Incomplete native context.");
                if(context.ContainsKey("biome"))
                    Need(((string?)context["gameMode"])?.StartsWith("PortalWarsGameVariant:GV_Hangman_",StringComparison.Ordinal)==true
                        && ((string?)context["map"])?.StartsWith("GF1047MapData:MapData_Hangman",StringComparison.Ordinal)==true
                        && (string?)context["mapCategory"]=="MapCategory.Hangman"
                        && (string?)context["variantCategory"]=="VariantCategory.Hangman","Biome context is only supported for Arena Royale.");
                string weapon=(string)context["weapon"]!;
                Need(Regex.IsMatch(weapon,@"\A(?:loadoutitem|dependentloadoutitem):[a-f0-9]{32}\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant),"Unknown native weapon context.");
                weapon=weapon.ToLowerInvariant();context.Remove("weapon");
                Need(int.TryParse((string?)context["team"],NumberStyles.None,CultureInfo.InvariantCulture,out int team) && team is >=0 and <=255
                    && (gameTeamId is null || team==gameTeamId),"Native context belongs to another team.");
                Need(((string?)context["gameMode"])?.StartsWith("PortalWarsGameVariant:GV_",StringComparison.Ordinal)==true
                    && ((string?)context["map"])?.StartsWith("GF1047MapData:",StringComparison.Ordinal)==true,"Unsupported native match context.");
                // The alternative kill source is verified for this Gun Game
                // preset only. Other modes keep their existing scoreboard path.
                if(field=="kills" && ((string?)context["gameMode"]!="PortalWarsGameVariant:GV_GunGame_FFA_Default"
                    || (string?)context["variantCategory"]!="VariantCategory.Arena.GunGame"
                    || (string?)context["mapCategory"]!="MapCategory.Arena"))continue;
                ulong total=totals.GetValueOrDefault(field!)+amount;
                Need(total<=1_000_000_000_000,"Native count total is too large.");totals[field!]=total;
                baseline??=(JsonObject)context.DeepClone();Need(JsonNode.DeepEquals(baseline,context),"Native context dimensions disagree.");
                if(!weapons.TryGetValue(weapon,out var counts))weapons.Add(weapon,counts=new JsonObject());
                Need(!counts.ContainsKey(field!),"Overlapping native counter contexts.");counts[field!]=(long)amount;
            }
            Need(weapons.Count is >0 and <=64,"Invalid native weapon context count.");
            return new JsonObject{["profile"]=WireProfile,["context"]=baseline,["weapons"]=new JsonArray(weapons.Select(w=>(JsonNode)new JsonObject{["item"]=w.Key,["counts"]=w.Value}).ToArray())};
        }
        catch(Exception error)when(error is InvalidDataException or InvalidOperationException or ArgumentException or KeyNotFoundException or NullReferenceException)
        {return null;}
    }
}
