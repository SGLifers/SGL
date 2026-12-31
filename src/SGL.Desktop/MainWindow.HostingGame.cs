using SGL.Core;

namespace SGL.Desktop;

public partial class MainWindow
{
    readonly HostingGameReader hostingGameReader = new();
    bool hostingGameBusy;
    DateTime hostingGameRetry, hostingGameReadAfter;

    void ApplyHostingGameDetails(HostingGameDetails details)
    {
        hostingDetails=details;
        HostingDetectedMode.Text=details.Mode.Length>0?details.Mode:"Waiting for game";
        HostingDetectedMap.Text=details.Map.Length>0?details.Map:"Waiting for game";
        HostingDetectedMode.ToolTip=HostingDetectedMap.ToolTip="Current game memory";
        ApplyHostControls(details.Controls?.Phase!="menu" && details.Membership is {State:"member" or "none" or "other"}?HostControlState.Unavailable("You are not the owner of this game lobby."):details.Controls);
        if(hostingOpenCode.Length==0 && !hostingLobbyBusy)
        {
            renderingHosting=true;
            try { HostingLobbyCode.Text=details.LobbyCode;HostingLobbyName.Text=details.LobbyName; }
            finally { renderingHosting=false; }
        }
        RefreshHostingLobbyButtons();
        if(hostingOpenCode.Length>0 && details.LobbyCode.Length>0 && details.LobbyCode!=hostingOpenCode && !hostingLobbyBusy && !hostingRecovering)
            HostingAnnouncementStatus.Text="A different game lobby is detected. Close the current announcement before opening another lobby.";
    }

    async Task RefreshHostingGameDetails()
    {
        if (hostingGameBusy || hostControlBusy || statisticsClosed || modStore==null || Arg("--no-mod-refresh")!=null || DateTime.UtcNow<hostingGameReadAfter) return;
        hostingGameReadAfter=DateTime.UtcNow.AddSeconds(3);
        if (hostControlState.Allows("kick") && DateTime.UtcNow >= nextBanSync) _ = SyncGlobalBans();
        hostingGameBusy=true;
        string root=modStore.Root;
        int generation=hostingGeneration;
        string? actor=hostingActor,announcement=hostingAnnouncementId;
        try
        {
            var game=await Task.Run(()=>statisticsProbe.Read(root));
            if(game!=null)
            {
                hostingObservedProcess=game;
                (System.Windows.Application.Current as App)?.Diagnostics?.Observe(game, StatisticsLogPath.Text);
            }
            await ObserveHostingEvents(game);
            if(game!=null && !HostingNeedsMemoryRead()){await CheckHostingOwnershipOnly(game);return;}
            bool rosterOnly=hostingRosterRefreshRequested && !hostingMemoryRefreshRequested && DateTime.UtcNow>=hostingEventSettleUntil;
            // Join notification can precede the native connection and team assignment.
            // Allow one lightweight follow-up, without polling an idle match.
            hostingRosterRefreshRequested=rosterOnly && hostingEvents?.Joined==true;
            bool snapshotRequested=hostingMemoryRefreshRequested;
            hostingMemoryRefreshRequested=false;
            HostingGameDetails details=HostingGameDetails.Unknown;
            if(game!=null)
            {
                bool killsOnly=hostAutoKickSettings.Enabled && hostControlState.Postgame && !snapshotRequested && DateTime.UtcNow>=hostingEventSettleUntil;
                var kind=rosterOnly?HostingReadKind.Roster:killsOnly?HostingReadKind.FinalKills:hostAutoKickSettings.Enabled?HostingReadKind.SnapshotWithKills:HostingReadKind.Snapshot;
                try
                {
                    details=await hostingGameReader.ReadAsync(game,kind:kind);
                    if(kind is HostingReadKind.Roster or HostingReadKind.FinalKills && details.Controls is {} controls)
                    {
                        if(HostContextKey(controls)==HostContextKey(hostControlState))
                            details=hostingDetails with {Controls=controls,Membership=details.Membership};
                        else RequestHostingMemoryRefresh();
                    }
                }
                catch(Exception error) when(error is IOException or InvalidOperationException or OperationCanceledException or System.Text.Json.JsonException or FormatException or NullReferenceException) { }
                var current=await Task.Run(()=>statisticsProbe.Read(root));
                if(current?.ProcessId!=game.ProcessId || current?.StartedAt!=game.StartedAt){details=HostingGameDetails.Unknown;game=null;}
            }
            else if(ConfirmedGameExit() is {} exited)details=details with {Membership=exited};
            if(statisticsClosed || modStore?.Root!=root || generation!=hostingGeneration || actor!=hostingActor || announcement!=hostingAnnouncementId) return;
            hostControlGame=game;
            await SynchronizeHostingGameDetails(details);
        }
        finally { hostingGameBusy=false; }
    }
    async Task SynchronizeHostingGameDetails(HostingGameDetails details)
    {
        ApplyHostingGameDetails(details);
        if(await CheckHostingAutomaticClose(details.Membership))return;
        TickHostingCreation();
        if(hostingCreation!=null)return;
        // Global policy sync runs separately from the game reader.
        if (hostControlState.Allows("kick") && DateTime.UtcNow >= nextBanSync) _ = SyncGlobalBans();
        await EnforceHostBans();
        await EnforceHostAutoKick();
        await TickHostingRotation();
        if(!await BalanceHostingJoin())await ApplyRememberedHostingBots();
        if(hostingOpenCode.Length==0 && details.LobbyCode.Length>0 && !hostingLobbyBusy && !hostingRecovering && hostingActor!=null)
            HostingAnnouncementStatus.Text="Game lobby detected. Choose Open Lobby to announce it.";
        if(hostingOpenCode.Length>0 && hostingAnnouncementId!=null && !hostingLobbyBusy && !hostingRecovering
            && details.Mode.Length>0 && DateTime.UtcNow>=hostingGameRetry
            && (details.LobbyCode.Length==0 || details.LobbyCode==hostingOpenCode)
            && (details.Mode!=hostingPublishedDetails.Mode || details.Map!=hostingPublishedDetails.Map))
        {
            hostingGameRetry=DateTime.UtcNow.AddSeconds(15);
            await SendHostingAnnouncement("update");
        }
    }

}
