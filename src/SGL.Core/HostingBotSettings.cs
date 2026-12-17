using System.Text.Json.Nodes;

namespace SGL.Core;

public sealed record HostingBotSettings(bool Enabled)
{
    public static HostingBotSettings? Read(JsonNode? node)
    {
        if(node is null)return null;
        if(node is JsonObject obj)
        {
            if(obj["enabled"] is JsonValue value && value.TryGetValue<bool>(out bool enabled))return new(enabled);
            // Earlier previews saved a bot count or a total population. Keep only the on/off choice.
            if(!obj.ContainsKey("enabled") && (obj["totalPlayers"]??obj["count"]) is JsonValue n
                && n.TryGetValue<int>(out int count) && count is >=0 and <=64
                && obj["autoRebalance"] is JsonValue b && b.TryGetValue<bool>(out _))return new(count>0);
        }
        throw new InvalidDataException("Choose Enable bots again to reset invalid bot settings.");
    }
    public JsonObject ToJson()=>new(){["enabled"]=Enabled};
    public bool NeedsCorrection(HostControlState state)
    {
        if(Enabled && state.LobbyCapacity is not (>=1 and <=64))return false;
        var active=state.Players.Where(p=>!p.IsSpectator).ToArray();
        int bots=!Enabled?0:Math.Max(0,state.LobbyCapacity.GetValueOrDefault()-active.Count(p=>!p.IsBot));
        if(state.BotCount!=bots || active.Count(p=>p.IsBot)!=bots)return true;
        if(!Enabled || state.IsFreeForAll!=false)return false;
        var teams=state.Teams.Where(t=>!t.IsSpectator).ToArray();if(teams.Length<2)return false;
        int low=teams.Min(t=>active.Count(p=>p.TeamId==t.Id));
        return teams.Any(t=>active.Count(p=>p.TeamId==t.Id)>low+1 && active.Any(p=>p.TeamId==t.Id && p.IsBot));
    }
}
