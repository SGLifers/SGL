using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using SGL.Core;

namespace SGL.Desktop;

public partial class MainWindow
{
    sealed record HostPlayerRow(HostPlayer Player,string TeamName,string? AccountId,string DisplayName)
    {
        public string Name=>DisplayName;
        public string Kind=>Player.IsHost?"Host":Player.IsBot?"Bot":"Player";
    }
    HostControlState hostControlState=HostControlState.Unavailable();
    StatisticsGameSession? hostControlGame;
    readonly HostingControlClient hostControlClient=new();
    readonly HostingAccountResolver hostAccountResolver=new();
    readonly HashSet<string> hostBanAttempts=[];
    bool renderingHostControls,hostControlBusy,hostVisibilityDirty;
    sealed record PendingHostKick(string Context,string PlayerId,string ConnectionId,string Name,DateTimeOffset Deadline);
    PendingHostKick? hostKickPending;
    Func<DateTimeOffset> hostControlClock=()=>DateTimeOffset.UtcNow;
    string? hostBanIssue;
    HostBan[] hostBans=[];
    CancellationTokenSource? hostControlCancel;
    Func<StatisticsGameSession,HostControlState,string,string,string,string,CancellationToken,Task<HostControlResult>>? hostControlTransport=null;
    Func<string,string,CancellationToken,Task>? hostControlStatsArm=null;
    HostingBanStore HostBanStore=>new(dataRoot);
    static string HostContextKey(HostControlState state)=>state.RuntimeSession+"\n"+state.Instance+"\n"+state.State+"\n"+state.Code;
    string HostBanAttemptKey(HostPlayer player)=>HostContextKey(hostControlState)+"\n"+player.Id+"\n"+player.ConnectionId;
    void InitializeHostControls()
    {
        RefreshHostBanList();
        HostBalanceJoins.IsChecked=(bool?)Preferences()["hostBalanceJoins"]??true;
        InitializeHostingBotSettings();
        InitializeHostAutoKick();
        Closed+=(_,_)=>hostControlCancel?.Cancel();
    }
    void RefreshHostBanList()
    {
        string? selected=(HostBanList.SelectedItem as HostBan)?.AccountId;
        try {hostBans=HostBanStore.Read();hostBanIssue=null;}
        catch(Exception e){hostBans=[];hostBanIssue=e.Message;}
        HostBanList.ItemsSource=hostBans;
        HostBanList.SelectedItem=hostBans.FirstOrDefault(b=>b.AccountId==selected);
        HostUnbanButton.IsEnabled=HostBanList.SelectedItem is HostBan && !hostControlBusy;
    }
    void ApplyHostControls(HostControlState? snapshot)
    {
        if(HostTeamTables==null)return;
        snapshot??=HostControlState.Unavailable();
        bool changed=HostContextKey(snapshot)!=HostContextKey(hostControlState);
        if(changed){hostVisibilityDirty=false;hostBanAttempts.Clear();}
        hostControlState=snapshot;
        if(HostBalanceJoins.IsChecked==true)joinBalance.Observe(snapshot,hostControlClock());
        if(hostControlGame!=null)
        {
            try {hostAccountResolver.Refresh(StatisticsLogPath.Text,hostControlGame);}
            catch(Exception e)when(e is IOException or UnauthorizedAccessException or System.Text.DecoderFallbackException or System.Text.RegularExpressions.RegexMatchTimeoutException){ }
        }
        var selected=hostSelectedPlayer?.Player;
        int? team=HostPlayerTeam.SelectedValue is int value?value:null;
        renderingHostControls=true;
        try
        {
            var players=snapshot.Players.Select(p=>new HostPlayerRow(p,p.IsSpectator?"Spectators":snapshot.IsFreeForAll==true?"Game":snapshot.Teams.FirstOrDefault(t=>t.Id==p.TeamId)?.Name??"Team "+p.TeamId,hostAccountResolver.Resolve(p,snapshot.Players),hostAccountResolver.DisplayName(p,snapshot.Players))).ToArray();
            hostRosterRows=players;hostSelectedPlayer=players.FirstOrDefault(p=>p.Player.Id==selected?.Id && p.Player.ConnectionId==selected.ConnectionId);
            RenderHostRoster(snapshot);
            var teams=snapshot.Teams.Where(t=>!t.IsSpectator).ToArray();
            if(snapshot.IsFreeForAll==true)teams=teams.Take(1).Select(t=>t with {Name="Game"}).ToArray();
            HostPlayerTeam.ItemsSource=teams;
            HostPlayerTeam.SelectedValue=teams.Any(t=>t.Id==team)?team:hostSelectedPlayer?.Player.TeamId;
            if(!hostVisibilityDirty || (string?)HostVisibility.SelectedValue==snapshot.Visibility.ToString(CultureInfo.InvariantCulture))
            {
                HostVisibility.SelectedValue=snapshot.Visibility is 1 or 2?snapshot.Visibility.ToString(CultureInfo.InvariantCulture):null;
                hostVisibilityDirty=false;
            }
            HostVisibilityLabel.Text="Visibility · "+(snapshot.Visibility==1?"Public":snapshot.Visibility==2?"Private":snapshot.Visibility==3?"Closed":"Unknown");
            HostBotCount.Text=snapshot.BotCanInitialize?"Bots · 0 · Fill with bots to enable":snapshot.BotCount is int bots?"Players · "+snapshot.Players.Count(p=>!p.IsBot && !p.IsSpectator)+" humans + "+bots+" bots":"Live bot control unavailable for this match";
            if(snapshot.Allows("bots") && !snapshot.BotFillSupported)HostBotCount.Text="Restart Splitgate after the collector update to use total-player bot targets.";
            if(snapshot.BotAutoRebalance is bool balance)HostBotCount.Text+=" · Auto-balance "+(balance?"on":"off");
        }
        finally {renderingHostControls=false;}
        if(!hostControlBusy && (changed || snapshot.Message.Length>0))
            HostControlStatus.Text=hostBanIssue??(snapshot.Message.Length>0?snapshot.Message:snapshot.Phase=="match"?"Hosting a match.":snapshot.Phase=="lobby"?"Custom lobby ready.":"Waiting for your hosted game lobby.");
        VerifyPendingHostKick(snapshot);
        RefreshHostControlButtons();
    }
    void VerifyPendingHostKick(HostControlState snapshot)
    {
        if(hostKickPending is not {} kick)return;
        var target=snapshot.Players.FirstOrDefault(p=>p.Id==kick.PlayerId);
        string? message=null;
        if(HostContextKey(snapshot)!=kick.Context || snapshot.Phase is not ("match" or "lobby"))
            message="Removal of "+kick.Name+" could not be confirmed because the game context changed.";
        else if(!snapshot.Players.Any(p=>p.IsHost) || target!=null && kick.ConnectionId.Length>0 && target.ConnectionId.Length==0)
        {
            // A partial/unavailable roster must not count as a successful kick.
            if(hostControlClock()>=kick.Deadline)message="Removal of "+kick.Name+" could not be confirmed; the roster is unavailable.";
        }
        else if(target==null || kick.ConnectionId.Length>0 && target.ConnectionId!=kick.ConnectionId)
            message=kick.Name+" is no longer in the roster.";
        else if(hostControlClock()>=kick.Deadline)
            message="Removal not confirmed: "+kick.Name+" is still in the roster. No retry was sent.";
        if(message!=null){hostKickPending=null;HostControlStatus.Text=message;}
    }
    void RefreshHostControlButtons()
    {
        if(!hostingReady || HostTeamTables==null || HostBanList==null || HostStartMatchButton==null)return;
        bool ready=!hostingCreationCompleting && !hostControlBusy && hostingRotationRun==null && hostingCreation==null && hostControlGame!=null && (hostControlState.Phase is "lobby" or "match");
        RefreshHostingCreationControls();
        HostStartMatchButton.IsEnabled=ready && hostControlState.Allows("start");
        HostRestartMatchButton.IsEnabled=ready && hostControlState.Allows("restart");
        HostEndMatchButton.IsEnabled=ready && hostControlState.Allows("end");
        HostVisibility.IsEnabled=HostVisibilityButton.IsEnabled=ready && hostControlState.Allows("visibility");
        HostBotTarget.IsEnabled=ready && !hostControlState.Postgame && hostControlState.BotFillSupported && hostControlState.BotSettingsSupported && hostControlState.Allows("bots");
        HostBotAutoBalance.IsEnabled=HostBotTarget.IsEnabled && hostControlState.BotSettingsSupported;
        HostBotsDefaultsButton.IsEnabled=!hostControlBusy && hostingRotationRun==null && hostingBotPreferencePresent;
        HostBotsApplyButton.IsEnabled=HostBotTarget.IsEnabled && int.TryParse(HostBotTarget.Text,NumberStyles.None,CultureInfo.InvariantCulture,out int count)&&count is >=0 and <=64;
        HostBotsOffButton.IsEnabled=HostBotTarget.IsEnabled && (hostControlState.BotCount>0 || rememberedHostingBots?.TotalPlayers>0);
        var selected=hostSelectedPlayer;
        HostPlayerTeam.IsEnabled=ready && selected!=null && hostControlState.Allows("team") && (!selected.Player.IsSpectator || hostControlState.Phase=="lobby" || selected.Player.CanPlay);
        HostSpectatePlayerButton.IsEnabled=ready && !hostControlState.Postgame && selected is {Player.IsBot:false,Player.IsSpectator:false,Player.CanSpectate:true} && hostControlState.Allows("spectate");
        HostMovePlayerButton.IsEnabled=HostPlayerTeam.IsEnabled && HostPlayerTeam.SelectedValue is int team && (team!=selected!.Player.TeamId || selected.Player.IsSpectator);
        HostKickPlayerButton.IsEnabled=ready && hostKickPending==null && selected is {Player.IsBot:false,Player.IsHost:false} && hostControlState.Allows("kick");
        HostBanPlayerButton.IsEnabled=HostKickPlayerButton.IsEnabled && selected?.AccountId!=null && hostBanIssue==null;
        HostUnbanButton.IsEnabled=!hostControlBusy && HostBanList.SelectedItem is HostBan;
        RefreshRotationButtons();
    }
    void HostPlayerSelected(object sender,SelectionChangedEventArgs e)
    {
        if(renderingHostControls || sender is not DataGrid grid)return;
        renderingHostControls=true;
        try
        {
            hostSelectedPlayer=grid.SelectedItem as HostPlayerRow;
            foreach(var other in hostRosterTables)if(other!=grid)other.SelectedItem=null;
            HostPlayerReason.Clear();
            if(hostSelectedPlayer is {} p)HostPlayerTeam.SelectedValue=p.Player.TeamId;
            RenderHostSelection();
        }
        finally {renderingHostControls=false;}
        RefreshHostControlButtons();
    }
    void HostTeamSelected(object sender,SelectionChangedEventArgs e){if(!renderingHostControls)RefreshHostControlButtons();}
    void HostBanSelected(object sender,SelectionChangedEventArgs e)=>RefreshHostControlButtons();
    void HostVisibilitySelected(object sender,SelectionChangedEventArgs e){if(!renderingHostControls)hostVisibilityDirty=true;}
    void HostBotTargetChanged(object sender,TextChangedEventArgs e)=>RefreshHostControlButtons();
    async void HostRefreshPlayers(object sender,RoutedEventArgs e){RequestHostingMemoryRefresh();await RefreshHostingGameDetails();}
    async void HostStartMatch(object sender,RoutedEventArgs e)=>await RunHostControl("start");
    async void HostRestartMatch(object sender,RoutedEventArgs e)
    {
        if(MessageBox.Show(this,"Restart the current match for everyone? Its interrupted stats will not count as a completed match.","Restart match",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)await RunHostControl("restart");
    }
    async void HostEndMatch(object sender,RoutedEventArgs e)
    {
        if(MessageBox.Show(this,"End the current match for everyone? Its interrupted stats will not count as a completed match.","End match",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)await RunHostControl("end");
    }
    async void HostApplyVisibility(object sender,RoutedEventArgs e)
    {if(HostVisibility.SelectedValue is string policy)await RunHostControl("visibility",value:policy);}
    async void HostApplyBots(object sender,RoutedEventArgs e)
    {if(int.TryParse(HostBotTarget.Text,NumberStyles.None,CultureInfo.InvariantCulture,out int count)&&count is >=0 and <=64)await ApplyHostingBots(new(count,HostBotAutoBalance.IsChecked==true),true);}
    async void HostDisableBots(object sender,RoutedEventArgs e)=>await ApplyHostingBots(new(0,HostBotAutoBalance.IsChecked==true),true);
    async void HostMovePlayer(object sender,RoutedEventArgs e)
    {if(hostSelectedPlayer is HostPlayerRow p && HostPlayerTeam.SelectedValue is int team)await RunHostControl("team",p.Player.Id,team.ToString(CultureInfo.InvariantCulture));}
    async void HostSpectatePlayer(object sender,RoutedEventArgs e)
    {if(hostSelectedPlayer is {} p && HostSpectatePlayerButton.IsEnabled)await RunHostControl("spectate",p.Player.Id);}
    async void HostKickPlayer(object sender,RoutedEventArgs e)
    {
        if(hostSelectedPlayer is not HostPlayerRow p)return;
        if(MessageBox.Show(this,"Remove "+p.Name+" from this lobby?","Kick player",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)
            await RunHostControl("kick",p.Player.Id,reason:HostPlayerReason.Text);
    }
    async void HostBanPlayer(object sender,RoutedEventArgs e)
    {
        if(hostSelectedPlayer is not HostPlayerRow p || p.AccountId==null || p.Player.IsBot || p.Player.IsHost)return;
        if(MessageBox.Show(this,"Ban "+p.Name+" from your hosted games? This local ban is enforced while SGL is running.","Ban player",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        try
        {
            HostBanStore.Add(p.AccountId,p.Name,HostPlayerReason.Text);RefreshHostBanList();
            hostBanAttempts.Add(HostBanAttemptKey(p.Player));
            await RunHostControl("kick",p.Player.Id,reason:HostPlayerReason.Text.Length>0?HostPlayerReason.Text:"Banned by host.");
        }
        catch(Exception error){HostControlStatus.Text=error.Message;}
    }
    void HostUnbanPlayer(object sender,RoutedEventArgs e)
    {
        if(HostBanList.SelectedItem is not HostBan ban)return;
        try {HostBanStore.Remove(ban.AccountId);RefreshHostBanList();HostControlStatus.Text="Unbanned "+ban.Name+".";}
        catch(Exception error){HostControlStatus.Text=error.Message;}
    }
    async Task<HostControlResult?> RunHostControl(string action,string target="",string value="",string reason="")
    {
        var state=hostControlState;var game=hostControlGame;
        if(hostControlBusy || game==null || hostingCreation!=null && action!="create" || (action=="kick" && hostKickPending!=null))return null;
        string actor=hostingActor??"",code=hostingOpenCode;
        bool resume=(action is "end" or "restart") && statisticsCollection!=null;
        using var cancel=new CancellationTokenSource();hostControlCancel=cancel;hostControlBusy=true;RefreshHostControlButtons();
        try
        {
            _=state.Command(Guid.NewGuid().ToString("N"),DateTimeOffset.UtcNow.ToUnixTimeSeconds()+10,action,target,value,reason);
            if(action is "team" or "spectate")joinBalance.Preserve(state.Players.Single(p=>p.Id==target));
            if(action=="start")
            {
                try {await ShuffleHostingTeams(game,state,cancel.Token);}
                catch(OperationCanceledException)when(!cancel.IsCancellationRequested)
                {throw new InvalidOperationException("Team shuffle timed out. No match was started; check the roster before trying again. The shuffle was not retried.");}
                if(statisticsClosed || HostContextKey(hostControlState)!=HostContextKey(state))return null;
            }
            if(action is "end" or "restart")
            {
                hostAutoKick.Suppress(state);
                if(resume)StopStatistics();
                await statisticsStopping;
                // Subscribe at the current log tail before a fast native restart
                // can emit the next match boundary. Never resume the old match.
                if(resume)await (hostControlStatsArm??ArmHostControlStatistics)(actor,code,cancel.Token);
            }
            HostControlStatus.Text="Sending game request…";
            var send=hostControlTransport??hostControlClient.Execute;
            var result=await send(game,state,action,target,value,reason,cancel.Token);
            if(!statisticsClosed && HostContextKey(hostControlState)==HostContextKey(state))
            {
                HostControlStatus.Text=result.Message;
                if(action=="kick" && result.Status is "requested" or "unconfirmed")
                {
                    var player=state.Players.First(p=>p.Id==target);
                    string name=hostRosterRows.FirstOrDefault(p=>p.Player.Id==target)?.Name??player.Name;
                    hostKickPending=new(HostContextKey(state),target,player.ConnectionId,name,hostControlClock().AddSeconds(8));
                    if(result.Status=="requested")HostControlStatus.Text="Removal requested for "+name+". Checking the roster…";
                }
                return result;
            }
            return null;
        }
        catch(OperationCanceledException)when(cancel.IsCancellationRequested){return null;}
        catch(Exception error){if(!statisticsClosed)HostControlStatus.Text=error.Message;return new("rejected",error.Message);}
        finally
        {
            if(action=="team" && reason.StartsWith("SGL-JOIN:",StringComparison.Ordinal) && state.Phase=="match")
                hostingRosterRefreshRequested=true;
            else RequestHostingMemoryRefresh();
            hostControlBusy=false;if(ReferenceEquals(hostControlCancel,cancel))hostControlCancel=null;
            if(resume && !statisticsClosed && actor==hostingActor && code==hostingOpenCode && code.Length>0 && !hostingLobbyBusy && HostingCollectStats.IsChecked==true)
            {
                var session=Session(LibraryRoot).Load();
                if((string?)session?["token"] is string token)try{StartStatistics(actor,token);}catch{ }
            }
            hostingGameReadAfter=DateTime.MinValue;RefreshHostControlButtons();
        }
    }
    async Task ArmHostControlStatistics(string actor,string code,CancellationToken cancel)
    {
        if(statisticsClosed || actor!=hostingActor || code!=hostingOpenCode || code.Length==0 || hostingLobbyBusy || HostingCollectStats.IsChecked!=true)
            throw new InvalidOperationException("Hosting changed. Refresh before ending or restarting the match.");
        var session=Session(LibraryRoot).Load();
        if((string?)session?["token"] is not string token)throw new InvalidOperationException("Sign in again before restarting with stats collection enabled.");
        StartStatistics(actor,token);
        var collection=statisticsCollection!;
        var deadline=DateTime.UtcNow.AddSeconds(4);
        while(ReferenceEquals(statisticsCollection,collection) && DateTime.UtcNow<deadline)
        {
            cancel.ThrowIfCancellationRequested();
            if(collection.Activity.Phase is "waiting_match" or "collecting")return;
            if(collection.Activity.Phase is "faulted" or "inactive")break;
            await Task.Delay(50,cancel);
        }
        throw new InvalidOperationException("Stats collection could not rearm. The match-control request was not sent; check collection status.");
    }
    async Task EnforceHostBans()
    {
        if(hostControlBusy || hostKickPending!=null || !hostControlState.Allows("kick") || hostControlGame==null || hostBans.Length==0 || hostBanIssue!=null)return;
        var rows=hostRosterRows;
        foreach(var row in rows)
        {
            string key=HostBanAttemptKey(row.Player);
            if(row.AccountId==null || !hostBans.Any(b=>b.AccountId==row.AccountId) || !hostBanAttempts.Add(key))continue;
            await RunHostControl("kick",row.Player.Id,reason:"Banned by host.");break;
        }
    }
}
