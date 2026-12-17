namespace SGL.Core;

public sealed record JoinTeamMove(HostPlayer Player, int Destination, bool HumansOnly)
{
    public string Guard => FormattableString.Invariant($"SGL-JOIN:{Player.TeamId}:{(Player.ConnectionId.Length == 0 ? "lobby" : Player.ConnectionId)}:{(HumansOnly ? "H" : "A")}");
}

/// <summary>Only a new arrival may be moved. Existing players form the baseline, even on uneven teams.</summary>
public sealed class HostingJoinBalance
{
    sealed record Candidate(int Team, DateTimeOffset Until);
    readonly Dictionary<string,Candidate> pending = [];
    readonly HashSet<string> known = [];
    string context = "";

    public void Reset()
    {
        context = "";
        known.Clear();
        pending.Clear();
    }

    static string Key(HostPlayer player) => player.ConnectionId.Length > 0 ? player.ConnectionId : player.Id;
    public void Preserve(HostPlayer player) => pending.Remove(Key(player));

    public void Observe(HostControlState state, DateTimeOffset now)
    {
        var teams = state.Teams.Where(t => !t.IsSpectator && t.Id != 255).Select(t => t.Id).Order().ToArray();
        if (!state.JoinBalanceSupported || state.IsFreeForAll != false || !state.Allows("team") ||
            state.RuntimeSession.Length == 0 || state.Code.Length == 0 || teams.Length < 2 ||
            !state.Players.Any(p => p.IsHost) || state.Phase is not ("match" or "lobby") ||
            state.Phase == "match" && state.Experience != "Experience.Name.Primary")
        { Reset(); return; }

        string current = string.Join('\n',state.RuntimeSession,state.Instance,state.Code,state.Phase,state.State,string.Join(',',teams));
        bool baseline = current != context;
        if (baseline) { Reset(); context = current; }
        var present = new HashSet<string>();
        foreach (var player in state.Players)
        {
            if (player.IsBot) continue;
            string key = Key(player);
            present.Add(key);
            // A controller may appear before its connection resolves. Never
            // promote a player already present at startup into a new join.
            bool arrived = !known.Contains(key) && !known.Contains(player.Id);
            if (player.IsHost || player.IsSpectator || baseline)
            {
                pending.Remove(key);
                known.Add(key);
                if (player.ConnectionId.Length > 0) known.Remove(player.Id);
                continue;
            }
            // During a join the game can report an unassigned seat (255)
            // before placing this player on a real team.
            if (!teams.Contains(player.TeamId) || state.Phase == "match" && player.ConnectionId.Length == 0) continue;
            known.Add(key);
            if (player.ConnectionId.Length > 0) known.Remove(player.Id);
            if (arrived)
                pending[key] = new(player.TeamId, now.AddSeconds(20));
            if (pending.TryGetValue(key, out var queued) && (queued.Team != player.TeamId || queued.Until < now))
                pending.Remove(key);
        }
        foreach (string id in pending.Keys.Where(id => !present.Contains(id)).ToArray()) pending.Remove(id);
    }

    public JoinTeamMove? Take(HostControlState state, bool humansOnly)
    {
        if (pending.Count == 0) return null;
        var sizes = state.Teams.Where(t => !t.IsSpectator && t.Id != 255).ToDictionary(t => t.Id, _ => 0);
        foreach (var player in state.Players.Where(p => !p.IsSpectator && (!p.IsBot || !humansOnly)))
        {
            if (!sizes.ContainsKey(player.TeamId)) return null;
            sizes[player.TeamId]++;
        }
        int smallest = sizes.Keys.OrderBy(id => sizes[id]).ThenBy(id => id).First();
        var candidate = state.Players.Where(p => pending.ContainsKey(Key(p)) && !p.IsBot && !p.IsHost && !p.IsSpectator)
            .OrderByDescending(p => sizes[p.TeamId]).FirstOrDefault();
        if (candidate == null || sizes[candidate.TeamId] - sizes[smallest] < 2)
        {
            pending.Clear();
            return null;
        }
        // Consume before sending. Other simultaneous arrivals are reconsidered
        // against a fresh roster, never against a predicted team assignment.
        Preserve(candidate);
        return new(candidate, smallest, humansOnly);
    }
}
