using System.Globalization;
using System.Windows;
using SGL.Core;

namespace SGL.Desktop;

public partial class MainWindow
{
    HostingBotSettings? rememberedHostingBots;
    string nativeBotsContext="";
    string hostingBotAttemptContext="";
    readonly HashSet<string> hostingBotAttemptSnapshots=new(StringComparer.Ordinal);
    DateTimeOffset hostingBotCorrectionUntil;
    int hostingBotCorrections;

    void InitializeHostingBotSettings()
    {
        try
        {
            rememberedHostingBots=HostingBotSettings.Read(Preferences()["hostingBots"]);
            RenderHostingBotPolicy();
        }
        catch(Exception error){rememberedHostingBots=null;HostBotPolicyStatus.Text=error.Message;}
    }
    static bool SupportsLobbyBots(HostControlState state)=>state.Allows("bots") && state.BotLobbySupported
        && state.BotSettingsSupported && state.BotFillSupported && state.BotTeamBalanceSupported;

    void RenderHostingBotPolicy()
    {
        var state=hostControlState;
        // With no saved override, follow modes that spawn bots. Keep the choice
        // for this match even when a full human roster temporarily needs none.
        if(state.Phase=="lobby")nativeBotsContext="";
        if(state.Phase=="match" && state.Experience=="Experience.Name.Primary" && state.BotCount>0)
            nativeBotsContext=HostContextKey(state);
        HostBotsEnabled.IsChecked=rememberedHostingBots?.Enabled ??
            (state.BotCount>0 || nativeBotsContext.Length>0 && nativeBotsContext==HostContextKey(state));
        HostBotPolicyStatus.Text=state.Phase!="match" || state.Postgame ? ""
            : !state.Allows("bots") ? "Bot control unavailable in this match."
            : !SupportsLobbyBots(state) ? "Restart Splitgate after the collector update."
            : state.LobbyCapacity==null ? "Waiting for the lobby size." : "";
    }
    void SaveHostingBotSettings(HostingBotSettings settings)
    {
        var prefs=Preferences();
        prefs.Remove("hostBalanceJoins");
        prefs["hostingBots"]=settings.ToJson();
        SGL.Core.Json.Atomic(Path.Combine(dataRoot,"settings.json"),prefs.ToJsonString());
        rememberedHostingBots=settings;RenderHostingBotPolicy();RefreshHostControlButtons();
    }
    async void HostBotsChanged(object sender,RoutedEventArgs e)
    {
        var settings=new HostingBotSettings(HostBotsEnabled.IsChecked==true);
        if(hostControlState.Phase=="lobby")
        {
            try {SaveHostingBotSettings(settings);}
            catch(Exception error){RenderHostingBotPolicy();HostBotPolicyStatus.Text=error.Message;}
        }
        else await ApplyHostingBots(settings,true);
    }
    async Task ApplyHostingBots(HostingBotSettings settings,bool remember)
    {
        var state=hostControlState;
        if(hostControlBusy || hostingRotationRun!=null || state.Phase!="match" || state.Postgame
            || !SupportsLobbyBots(state) || settings.Enabled && state.LobbyCapacity==null)
        {RenderHostingBotPolicy();return;}
        string context=HostContextKey(state);
        string population=HostingBotPopulationKey(state);
        if(remember || hostingBotAttemptContext!=population)
        {hostingBotAttemptSnapshots.Clear();hostingBotCorrections=2;hostingBotCorrectionUntil=hostControlClock().AddSeconds(10);}
        hostingBotAttemptSnapshots.Add(HostingBotSnapshotKey(state));
        // Pregame has its own temporary spawner/options. A manual choice there
        // still needs restoring after the real gameplay phase starts.
        hostingBotAttemptContext=state.Experience=="Experience.Name.Primary"?population:"";
        var result=await RunHostControl("bots",value:settings.Enabled?"1":"0",reason:"fill:lobby");
        if(statisticsClosed || HostContextKey(hostControlState)!=context)return;
        RenderHostingBotPolicy();
        if(result?.Status is "verified" or "requested")
        {
            if(remember)
            {
                try {SaveHostingBotSettings(settings);}
                catch(Exception error){HostBotPolicyStatus.Text="Applied this match, but bot settings could not be saved: "+error.Message;}
            }
        }
        else {hostingBotCorrections=0;HostBotPolicyStatus.Text="Bot change unconfirmed. Check the roster before trying again.";}
    }
    static string HostingBotPopulationKey(HostControlState state)=>HostContextKey(state)+"\n"+state.LobbyCapacity+"\n"+string.Join("|",state.Players.Where(p=>!p.IsBot && !p.IsSpectator).OrderBy(p=>p.Id,StringComparer.Ordinal).Select(p=>p.Id+":"+p.ConnectionId+":"+p.TeamId.ToString(CultureInfo.InvariantCulture)));
    static string HostingBotSnapshotKey(HostControlState state)=>state.BotCount+":"+state.IsFreeForAll+":"+string.Join(",",state.Teams.Where(t=>!t.IsSpectator).Select(t=>t.Id).Order())+"\n"+string.Join("|",state.Players.Where(p=>p.IsBot && !p.IsSpectator).OrderBy(p=>p.Id,StringComparer.Ordinal).Select(p=>p.Id+":"+p.TeamId));
    async Task ApplyRememberedHostingBots()
    {
        var state=hostControlState;
        // A lobby observation permits a new match even if Unreal reuses its old
        // object names. A transient failed read must never cause another write.
        if(state.Phase=="lobby")
        {
            if(state.Allows("start") && state.Allows("select"))hostingBotAttemptContext="";
            return;
        }
        if(state.Phase=="match" && state.Experience!="Experience.Name.Primary")
        {hostingBotAttemptContext="";hostingBotAttemptSnapshots.Clear();return;}
        var settings=rememberedHostingBots ?? (nativeBotsContext.Length>0 && nativeBotsContext==HostContextKey(state) ? new HostingBotSettings(true) : null);
        if(settings==null || hostControlBusy || hostingRotationRun!=null || statisticsClosed || hostControlGame==null
            || state.Phase!="match" || state.Experience!="Experience.Name.Primary" || state.Code.Length==0 || state.RuntimeSession.Length==0
            || !SupportsLobbyBots(state) || settings.Enabled && state.LobbyCapacity==null || !state.Players.Any(p=>p.IsHost))return;
        if(hostingBotAttemptContext.StartsWith(HostContextKey(state)+"\n",StringComparison.Ordinal) && hostingBotAttemptContext!=HostingBotPopulationKey(state)
            && !settings.NeedsCorrection(state) && state.BotAutoRebalance==true)
        {hostingBotAttemptContext=HostingBotPopulationKey(state);return;}
        if(hostingBotAttemptContext==HostingBotPopulationKey(state))
        {
            // A bounded follow-up requires new native roster evidence after an
            // accepted change. Never resend an unchanged or failed snapshot.
            if(hostingBotCorrections<=0 || hostControlClock()>hostingBotCorrectionUntil
                || !settings.NeedsCorrection(state) || hostingBotAttemptSnapshots.Contains(HostingBotSnapshotKey(state)))return;
            hostingBotCorrections--;
        }
        // Human team/spectator changes matter even with an unchanged total.
        // The native operation balances managed bots after reconciling count.
        await ApplyHostingBots(settings,false);
    }
}
