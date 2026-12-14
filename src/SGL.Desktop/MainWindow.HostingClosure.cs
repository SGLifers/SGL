using System.Diagnostics;
using SGL.Core;

namespace SGL.Desktop;

public partial class MainWindow
{
    readonly HostingLobbyClosure hostingClosure=new();
    StatisticsGameSession? hostingObservedProcess;
    DateTimeOffset hostingOwnershipReadAfter,hostingAutoCloseAfter;
    string hostingPreparedClosure="";
    bool hostingAutoCloseBlocked,hostingCloseRetryAllowed;
    int hostingCloseRetrySeconds;
    async Task CheckHostingOwnershipOnly(StatisticsGameSession game)
    {
        if((hostingOpenCode.Length==0 || hostingAnnouncementId==null) && !hostAutoKickSettings.Enabled || hostingLobbyBusy || hostingRecovering)return;
        var now=hostControlClock();
        if(now<hostingOwnershipReadAfter)return;
        hostingOwnershipReadAfter=now.AddSeconds(10);
        string? announcement=hostingAnnouncementId,actor=hostingActor;
        int generation=hostingGeneration;
        string endpoint=HostingEndpoint;
        HostingGameDetails details=HostingGameDetails.Unknown;
        try {details=await hostingGameReader.ReadAsync(game,kind:HostingReadKind.Membership);}
        catch(Exception error)when(error is IOException or InvalidOperationException or OperationCanceledException or System.Text.Json.JsonException){ }
        if(statisticsClosed || generation!=hostingGeneration || actor!=hostingActor || announcement!=hostingAnnouncementId || endpoint!=HostingEndpoint)return;
        if(details.Membership is {} member && member.State=="host" && member.GameInstance==hostControlState.Instance && member.GameState==hostControlState.State
            && member.Experience==hostControlState.Experience && member.RuntimeSession==hostControlState.RuntimeSession)
            hostAutoKick.ConfirmActive(hostControlState,hostControlClock());
        else if(details.Membership is {} changed && changed.Experience!=hostControlState.Experience && changed.GameState.Length>0)RequestHostingMemoryRefresh();
        if(details.Membership is {State:"member" or "none" or "other"})ApplyHostingGameDetails(details);
        await CheckHostingAutomaticClose(details.Membership);
    }
    HostingMembership? ConfirmedGameExit()
    {
        if(hostingObservedProcess is not {} known)return null;
        bool ended=false;
        try {using var process=Process.GetProcessById(known.ProcessId);ended=process.HasExited || process.StartTime.ToUniversalTime()!=known.StartedAt.UtcDateTime;}
        catch(ArgumentException){ended=true;}
        catch(Exception error)when(error is InvalidOperationException or System.ComponentModel.Win32Exception){ }
        return ended?new("exited","","process:"+known.ProcessId){RuntimeSession=known.StartedAt.Ticks.ToString(),ObservationId=Guid.NewGuid().ToString("N"),CapturedAt=hostControlClock()}:null;
    }
    async Task<bool> CheckHostingAutomaticClose(HostingMembership? membership)
    {
        string announcement=hostingAnnouncementId??"",code=hostingOpenCode;
        var decision=hostingClosure.Observe(announcement,code,membership,hostControlClock());
        if(decision==null)return hostingClosure.Pending;
        string key=hostingActor+"|"+HostingEndpoint+"|"+decision.AnnouncementId;
        if(key!=hostingPreparedClosure)
        {
            hostingPreparedClosure=key;hostingAutoCloseBlocked=false;hostingAutoCloseAfter=DateTimeOffset.MinValue;
            StopHostingRotation(decision.Reason,true);StopStatistics();
            HostingAnnouncementStatus.Text=decision.Reason+" Closing the Discord announcement…";
        }
        if(hostingLobbyBusy || hostingRecovering || hostingActor==null || hostingAutoCloseBlocked || hostControlClock()<hostingAutoCloseAfter)return true;
        hostingAutoCloseAfter=hostControlClock().AddSeconds(30);
        await SendHostingAnnouncement("close");
        if(hostingOpenCode==code && hostingAnnouncementId==announcement)
        {
            hostingAutoCloseBlocked=!hostingCloseRetryAllowed;
            hostingAutoCloseAfter=hostControlClock().AddSeconds(Math.Max(30,hostingCloseRetrySeconds));
            HostingAnnouncementStatus.Text=hostingAutoCloseBlocked
                ? decision.Reason+" Automatic close was not confirmed. Check Discord, then use Close Lobby."
                : decision.Reason+" Closing in Discord will retry when the service is available.";
        }
        return true;
    }
}
