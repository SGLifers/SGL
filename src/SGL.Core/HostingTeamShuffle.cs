namespace SGL.Core;

/// <summary>Verifies native team randomization against the lobby and exact participant identities.</summary>
public sealed class HostingTeamShuffle
{
    readonly HostControlState origin;
    public bool Skipped {get;}
    static string Context(HostControlState state)=>state.RuntimeSession+"\n"+state.Instance+"\n"+state.State+"\n"+state.Code;
    static IEnumerable<(string,string,bool,bool,bool,int)> Roster(HostControlState state)=>state.Players.OrderBy(p=>p.Id,StringComparer.Ordinal)
        .Select(p=>(p.Id,p.ConnectionId,p.IsHost,p.IsBot,p.IsSpectator,p.IsSpectator||p.IsBot?p.TeamId:-1));
    static string Teams(HostControlState state)=>string.Join(',',state.Teams.Where(t=>!t.IsSpectator).Select(t=>t.Id).Order());
    public HostingTeamShuffle(HostControlState state)
    {
        if(state.Phase!="lobby" || state.RuntimeSession.Length==0 || state.Code.Length==0 || !state.Players.Any(p=>p.IsHost))
            throw new InvalidOperationException("Wait for your hosted lobby before shuffling teams.");
        origin=state;
        var players=state.Players.Where(p=>!p.IsBot&&!p.IsSpectator).ToArray();
        if(state.IsFreeForAll==true || players.Length<2){Skipped=true;return;}
        if(!state.TeamShuffleSupported)throw new InvalidOperationException("Team shuffling needs the updated collector. Close Splitgate so SGL can install it, then relaunch the game.");
        var teams=state.Teams.Where(t=>!t.IsSpectator).Select(t=>t.Id).ToArray();
        if(state.IsFreeForAll!=false || teams.Length<2 || !state.Allows("shuffle") || teams.Distinct().Count()!=teams.Length
            || players.Any(p=>!teams.Contains(p.TeamId)))
            throw new InvalidOperationException("Team layout is unavailable. Refresh the lobby or turn off Shuffle teams before starting.");

    }
    public void Validate(HostControlState state)
    {
        if(state.Phase!="lobby" || Context(state)!=Context(origin) || state.IsFreeForAll!=origin.IsFreeForAll
            || Teams(state)!=Teams(origin) || !Roster(state).SequenceEqual(Roster(origin)))
            throw new InvalidOperationException("The lobby, teams or players changed during shuffling. No match was started; check the roster before trying again.");
    }
    public bool Verified(HostControlState state)
    {
        Validate(state);
        if(Skipped)return true;
        var teams=state.Teams.Where(t=>!t.IsSpectator).Select(t=>t.Id).ToArray();
        var players=state.Players.Where(p=>!p.IsBot&&!p.IsSpectator).ToArray();
        if(players.Any(p=>!teams.Contains(p.TeamId)))return false;
        var sizes=teams.Select(t=>players.Count(p=>p.TeamId==t)).ToArray();
        return sizes.Max()-sizes.Min()<=1;
    }
}
