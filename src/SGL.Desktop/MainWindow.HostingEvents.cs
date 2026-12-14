using SGL.Core;

namespace SGL.Desktop;

public partial class MainWindow
{
    HostingGameEvents? hostingEvents;
    string hostingEventSource="";
    DateTime hostingEventSettleUntil;
    bool hostingMemoryRefreshRequested=true;
    bool hostingRosterRefreshRequested;
    string? hostingEventIssue;
    void RequestHostingMemoryRefresh()
    {
        hostingMemoryRefreshRequested=true;
        hostingEventSettleUntil=DateTime.UtcNow.AddSeconds(8);
        hostingGameReadAfter=DateTime.MinValue;
    }
    void CloseHostingEvents(){hostingEvents?.Dispose();hostingEvents=null;hostingEventSource="";}
    async Task ObserveHostingEvents(StatisticsGameSession? game)
    {
        string source=game==null?"":game.ProcessId+"|"+game.StartedAt.Ticks+"|"+StatisticsLogPath.Text;
        if(source!=hostingEventSource)
        {
            CloseHostingEvents();hostingMemoryRefreshRequested=true;
            if(game!=null)
            {
                try {hostingEvents=new(StatisticsLogPath.Text);hostingEventSource=source;hostingEventIssue=hostingEvents.Issue;}
                catch(Exception error)when(error is IOException or UnauthorizedAccessException or ArgumentException){hostingEventSource=source;hostingEventIssue="Game notifications unavailable. Use Refresh players; check the game log location in Settings.";}
            }
        }
        if(hostingEvents is {} events)
        {
            bool changed=await Task.Run(events.Consume);
            if(statisticsClosed || !ReferenceEquals(hostingEvents,events))return;
            hostingEventIssue=events.Issue;
            if(events.LostContinuity)hostAutoKick.Suppress(hostControlState);
            if(changed)
            {
                if(events.MatchChanged || hostControlState.Phase!="match" || hostControlState.Experience!="Experience.Name.Primary")RequestHostingMemoryRefresh();
                else hostingRosterRefreshRequested=true;
            }
        }
        if(hostingEventIssue!=null)HostControlStatus.Text=hostingEventIssue;
    }
    bool HostingNeedsMemoryRead()=>hostingMemoryRefreshRequested || hostingRosterRefreshRequested || DateTime.UtcNow<hostingEventSettleUntil
        || hostControlState.Phase!="match" || hostControlState.Experience!="Experience.Name.Primary"
        || hostingRotationRun!=null || hostKickPending!=null;
}
