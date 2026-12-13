using System.Text.Json.Nodes;

namespace SGL.Core;

public sealed record HostingBotSettings(int TotalPlayers,bool AutoRebalance)
{
    public static HostingBotSettings? Read(JsonNode? node)
    {
        if(node is null)return null;
        // Preview preferences used count for a fixed bot count. The same chosen
        // number now means the total population, as the Hosting controls state.
        if(node is not JsonObject obj || (obj["totalPlayers"]??obj["count"]) is not JsonValue n || !n.TryGetValue<int>(out int count) || count is <0 or >64
            || obj["autoRebalance"] is not JsonValue b || !b.TryGetValue<bool>(out bool balance))
            throw new InvalidDataException("Saved bot settings are invalid. Choose Set bots again or Use mode defaults.");
        return new(count,balance);
    }
    public JsonObject ToJson()=>new(){["totalPlayers"]=TotalPlayers,["autoRebalance"]=AutoRebalance};
    public bool NeedsCorrection(HostControlState state)
    {
        var active=state.Players.Where(p=>!p.IsSpectator).ToArray();
        int bots=TotalPlayers==0?0:Math.Max(0,TotalPlayers-active.Count(p=>!p.IsBot));
        if(state.BotCount!=bots || active.Count(p=>p.IsBot)!=bots)return true;
        if(!AutoRebalance || state.IsFreeForAll!=false)return false;
        var teams=state.Teams.Where(t=>!t.IsSpectator).ToArray();if(teams.Length<2)return false;
        int low=teams.Min(t=>active.Count(p=>p.TeamId==t.Id));
        return teams.Any(t=>active.Count(p=>p.TeamId==t.Id)>low+1 && active.Any(p=>p.TeamId==t.Id && p.IsBot));
    }
}
