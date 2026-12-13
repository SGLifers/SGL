namespace SGL.Core;

public sealed record HostRosterSection(string Name,int? TeamId,bool IsSpectator,HostPlayer[] Players);

public static class HostingRoster
{
    public static HostRosterSection[] Sections(HostControlState state)
    {
        if(state.Phase is not ("match" or "lobby"))return [];
        var playing=state.Players.Where(p=>!p.IsSpectator).ToArray();
        var groups=new List<HostRosterSection>();
        if(state.IsFreeForAll==true)groups.Add(new("Game",null,false,playing));
        else
        {
            var teams=state.Teams.Where(t=>!t.IsSpectator).ToList();
            foreach(int id in playing.Select(p=>p.TeamId).Distinct())
                if(teams.All(t=>t.Id!=id))teams.Add(new(id,"Team "+id,false));
            foreach(var team in teams.OrderBy(t=>t.Id))groups.Add(new(team.Name,team.Id,false,playing.Where(p=>p.TeamId==team.Id).ToArray()));
        }
        groups.Add(new("Spectators",state.Teams.FirstOrDefault(t=>t.IsSpectator)?.Id,true,state.Players.Where(p=>p.IsSpectator).ToArray()));
        return groups.ToArray();
    }
}
