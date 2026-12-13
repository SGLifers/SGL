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
        ApplyHostControls(details.Controls);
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
        if (hostingGameBusy || statisticsClosed || modStore==null || Arg("--no-mod-refresh")!=null || DateTime.UtcNow<hostingGameReadAfter) return;
        hostingGameReadAfter=DateTime.UtcNow.AddSeconds(3);
        hostingGameBusy=true;
        string root=modStore.Root;
        try
        {
            var game=await Task.Run(()=>statisticsProbe.Read(root));
            HostingGameDetails details=HostingGameDetails.Unknown;
            if(game!=null)
            {
                try { details=await hostingGameReader.ReadAsync(game); }
                catch(Exception error) when(error is IOException or InvalidOperationException or OperationCanceledException or System.Text.Json.JsonException or FormatException or NullReferenceException) { }
                var current=await Task.Run(()=>statisticsProbe.Read(root));
                if(current?.ProcessId!=game.ProcessId || current?.StartedAt!=game.StartedAt){details=HostingGameDetails.Unknown;game=null;}
            }
            if(statisticsClosed || modStore?.Root!=root) return;
            hostControlGame=game;
            await SynchronizeHostingGameDetails(details);
        }
        finally { hostingGameBusy=false; }
    }
    async Task SynchronizeHostingGameDetails(HostingGameDetails details)
    {
        ApplyHostingGameDetails(details);
        // Enforce local policy before waiting on a Discord announcement update.
        await EnforceHostBans();
        await EnforceHostAutoKick();
        await TickHostingRotation();
        await ApplyRememberedHostingBots();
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
