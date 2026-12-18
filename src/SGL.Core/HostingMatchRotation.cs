namespace SGL.Core;

/// <summary>One bounded, context-bound map/mode transition. Never retries native writes.</summary>
public sealed class HostingMatchRotation
{
    public HostingSpin Choice { get; }
    public string MapFileId { get; }
    public string ModeSelector { get; }
    public string MapSelector {get;}
    public DateTimeOffset Began { get; }
    public string Stage { get; private set; }
    public string Message { get; private set; }="Preparing next match…";
    public bool Finished=>Stage is "done" or "stopped";
    readonly string instance,runtime,code;
    DateTimeOffset? postgameAt,lobbyAt;
    string selectionId="";
    readonly bool startAfterSelection;
    bool awaiting;
    public HostingMatchRotation(HostControlState state,HostingSpin choice,string mapFileId,DateTimeOffset now,string? modeSelector=null,string? mapSelector=null,bool startAfterSelection=true)
    {
        if(!state.RotationSupported || state.Phase is not ("match" or "lobby") || state.Code.Length==0 || state.RuntimeSession.Length==0)
            throw new InvalidOperationException("Wait for your hosted lobby and the updated collector.");
        HostingRotation.Name(choice.Gamemode);HostingRotation.Name(choice.Map);
        this.startAfterSelection=startAfterSelection;
        Choice=choice;MapFileId=mapFileId;ModeSelector=HostingRotation.Name(modeSelector??choice.ModeSelector([]));MapSelector=HostingRotation.Name(mapSelector??choice.Map);Began=now;instance=state.Instance;runtime=state.RuntimeSession;code=state.Code;
        Stage=state.Phase=="lobby"?"lobby":state.Postgame?"postgame":"ending";
    }
    public void Stop(string message="Rotation stopped."){Stage="stopped";Message=message;awaiting=false;}
    public string? Next(HostControlState state,DateTimeOffset now,bool captureReady)
    {
        if(Finished || awaiting)return null;
        if(now-Began>TimeSpan.FromSeconds(100)){Stop("Rotation timed out. No action was retried; check the game lobby.");return null;}
        if(state.Phase is not ("match" or "lobby")){Message="Waiting for the game lobby…";return null;}
        if(state.Instance!=instance || state.RuntimeSession!=runtime || state.Code.Length>0 && state.Code!=code)
        {Stop("The hosting session changed. Rotation stopped.");return null;}
        // Selection and start already required an observed lobby. A fresh live
        // match may legitimately reuse the previous world's full object names.
        if(Stage=="launching" && state.Phase=="match" && !state.Postgame)
        {Stage="done";Message="Next match started: "+Choice.SelectionName+" · "+Choice.Map;return null;}
        if(Stage=="ending")return Send("end","Ending the current match…");
        if(Stage is "postgame" or "returning")
        {
            if(state.Phase=="lobby")Stage="lobby";
            else if(state.Postgame && Stage=="postgame")
            {
                postgameAt??=now;
                if(!captureReady || now-postgameAt<TimeSpan.FromSeconds(8)){Message="Waiting for the completed scoreboard…";return null;}
                return Send("return","Returning to the custom lobby…");
            }
            else {Message=Stage=="returning"?"Waiting for the custom lobby…":"Waiting for the match to finish…";return null;}
        }
        if(Stage=="lobby")
        {
            if(state.Phase!="lobby"){Stop("The lobby changed before selection. Rotation stopped.");return null;}
            lobbyAt??=now;
            if(!captureReady || now-lobbyAt<TimeSpan.FromSeconds(1)){Message="Waiting for the lobby and scoreboard…";return null;}
            if(!state.Allows("select")){Message="Waiting for lobby controls before selecting the next match…";return null;}
            return Send("select","Applying "+Choice.SelectionName+" · "+Choice.Map+"…");
        }
        if(Stage=="applying")
        {
            if(state.Phase!="lobby"){Stop("The lobby changed while selecting the next match.");return null;}
            if(state.Selection is not {} result || result.Id!=selectionId)return null;
            if(result.Status=="rejected"){Stop(result.Message);return null;}
            if(result.Status=="verified")
            {
                if(!state.Allows("start")){Message="Selection applied. Waiting for lobby controls. If Select Map is still open, press Back.";return null;}
                if(startAfterSelection)return Send("start","Starting the next match…");
                Stage="done";
                Message=$"Applied {Choice.SelectionName} · {Choice.Map}. Choose Start match when ready.";
            }
        }
        return null;
    }
    string Send(string action,string message){awaiting=true;Message=message;return action;}
    public void Acknowledge(string action,HostControlResult result)
    {
        if(Finished)return;
        awaiting=false;
        if(result.Status is not ("requested" or "verified")){Stop(result.Message);return;}
        Stage=action switch {"end"=>"postgame","return"=>"returning","select"=>"applying","start"=>"launching",_=>"stopped"};
        if(action=="select")
        {
            if(result.RequestId.Length!=32){Stop("The game did not identify this lobby selection. No start request was sent.");return;}
            selectionId=result.RequestId;
        }
    }
}
