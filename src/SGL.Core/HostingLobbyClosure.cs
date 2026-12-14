namespace SGL.Core;

public sealed record HostingMembership(string State,string Code,string GameInstance)
{
    public string GameState {get;init;}="";
    public string Experience {get;init;}="";
    public string RuntimeSession {get;init;}="";
    public string ObservationId {get;init;}="";
    public DateTimeOffset CapturedAt {get;init;}
}
public sealed record HostingLobbyCloseDecision(string AnnouncementId,string Code,string Reason);

/// <summary>Requires independent fresh observations. Missing data is not ownership loss.</summary>
public sealed class HostingLobbyClosure
{
    string target="",candidate="",lastObservation="";
    DateTimeOffset since,lastAt;
    HostingLobbyCloseDecision? decision;
    public bool Pending=>candidate.Length>0 || decision!=null;
    public HostingLobbyCloseDecision? Observe(string announcement,string code,HostingMembership? membership,DateTimeOffset now)
    {
        string next=announcement+"|"+code;
        if(next!=target){target=next;candidate=lastObservation="";decision=null;}
        if(announcement.Length!=32 || code.Length!=6){candidate="";decision=null;return null;}
        if(decision!=null)return decision;
        if(membership==null || membership.ObservationId.Length==0 || membership.RuntimeSession.Length==0
            || membership.CapturedAt<now.AddSeconds(-15) || membership.CapturedAt>now.AddSeconds(5))
        {candidate=lastObservation="";return null;}
        string reason=membership.State switch
        {
            "member"=>"You are no longer the lobby host.","none"=>"You left the game lobby.","exited"=>"Splitgate exited.",
            "other"=>"You joined another lobby.","host" when membership.Code.Length==6 && membership.Code!=code=>"You changed game lobbies.",_=>""
        };
        if(reason.Length==0){candidate=lastObservation="";return null;}
        if(membership.ObservationId==lastObservation)return null;
        string key=membership.State+"|"+membership.Code+"|"+membership.GameInstance+"|"+membership.RuntimeSession;
        lastObservation=membership.ObservationId;
        if(candidate!=key || now<lastAt || now-lastAt>TimeSpan.FromSeconds(30))
        {candidate=key;since=lastAt=now;return null;}
        lastAt=now;
        if(now-since<TimeSpan.FromSeconds(6))return null;
        return decision=new(announcement,code,reason);
    }
}
