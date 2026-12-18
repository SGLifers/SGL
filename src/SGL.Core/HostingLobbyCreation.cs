namespace SGL.Core;

/// <summary>One creation, bound to its native request and game runtime. Does not start or announce a match.</summary>
public sealed class HostingLobbyCreation(HostControlState origin,HostingSpin choice,DateTimeOffset started)
{
    public const string DefaultName="SplitgateLifers";
    public HostingSpin Choice {get;}=choice;
    public string RequestId {get;private set;}="";
    public bool Finished {get;private set;}
    public bool Created {get;private set;}
    public string Message {get;private set;}="Creating SplitgateLifers…";
    public void Acknowledge(HostControlResult? result)
    {
        if(result is not {Status:"requested",RequestId.Length:32})
        {Finished=true;Message=result?.Message??"Lobby creation was not confirmed. Check the game before trying again.";return;}
        RequestId=result.RequestId;
    }
    public void Observe(HostControlState state,string lobbyName,DateTimeOffset now)
    {
        if(Finished)return;
        if(now-started>TimeSpan.FromSeconds(75)){Finished=true;Message="Lobby creation timed out. Check the game before trying again; no create request was retried.";return;}
        if(state.Phase=="unavailable")return;
        if(state.Instance!=origin.Instance || state.RuntimeSession!=origin.RuntimeSession)
        {Finished=true;Message="The game session changed. Lobby creation stopped.";return;}
        if(state.Phase=="match")
        {Finished=true;Message="The match is already running. No automatic start was sent.";return;}
        if(state.Selection is not {} selection || selection.Id!=RequestId)
        {
            if(state.Phase=="lobby")Message="Waiting for the game to confirm the requested matchup…";
            return;
        }
        Message=selection.Message;
        if(selection.Status=="rejected"){Finished=true;return;}
        if(selection.Status=="verified" && state.Phase=="lobby" && state.Code.Length==6 && lobbyName==DefaultName)
        {
            // A committed configuration can arrive while the map picker still covers the lobby.
            if(!state.Allows("start")){Message="Lobby created. Waiting for lobby controls. If Select Map is still open, press Back.";return;}
            Created=Finished=true;Message="SplitgateLifers created · "+Choice.SelectionName+" · "+Choice.Map+".";
        }
    }
}
