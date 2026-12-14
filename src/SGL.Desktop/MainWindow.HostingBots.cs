using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows;
using SGL.Core;

namespace SGL.Desktop;

public partial class MainWindow
{
    HostingBotSettings? rememberedHostingBots;
    bool hostingBotPreferencePresent;
    string hostingBotAttemptContext="";
    readonly HashSet<string> hostingBotAttemptSnapshots=new(StringComparer.Ordinal);
    DateTimeOffset hostingBotCorrectionUntil;
    int hostingBotCorrections;

    void InitializeHostingBotSettings()
    {
        try
        {
            var node=Preferences()["hostingBots"];hostingBotPreferencePresent=node!=null;
            rememberedHostingBots=HostingBotSettings.Read(node);
            if(rememberedHostingBots is {} settings)
            {
                HostBotTarget.Text=settings.TotalPlayers.ToString(CultureInfo.InvariantCulture);
                HostBotAutoBalance.IsChecked=settings.AutoRebalance;
            }
            RenderHostingBotPolicy();
        }
        catch(Exception error){rememberedHostingBots=null;HostBotPolicyStatus.Text=error.Message;}
    }
    void RenderHostingBotPolicy()
    {
        HostBotPolicyStatus.Text=rememberedHostingBots is {} settings
            ? settings.TotalPlayers==0?"Saved for future matches: bots disabled.":"Saved total: "+settings.TotalPlayers+" humans + bots · Auto-balance "+(settings.AutoRebalance?"on":"off")+"."
            : "Fill with bots saves the total player target for future hosted matches.";
    }
    void SaveHostingBotSettings(HostingBotSettings? settings)
    {
        var prefs=Preferences();
        if(settings==null)prefs.Remove("hostingBots");else prefs["hostingBots"]=settings.ToJson();
        SGL.Core.Json.Atomic(Path.Combine(dataRoot,"settings.json"),prefs.ToJsonString());
        rememberedHostingBots=settings;hostingBotPreferencePresent=settings!=null;RenderHostingBotPolicy();RefreshHostControlButtons();
    }
    void HostUseBotDefaults(object sender,RoutedEventArgs e)
    {
        if(hostControlBusy || hostingRotationRun!=null)return;
        try {SaveHostingBotSettings(null);HostBotPolicyStatus.Text="Future matches use their gamemode's bot settings. Current match unchanged.";}
        catch(Exception error){HostBotPolicyStatus.Text=error.Message;}
    }
    async Task ApplyHostingBots(HostingBotSettings settings,bool remember)
    {
        var state=hostControlState;
        if(hostControlBusy || hostingRotationRun!=null || !state.Allows("bots") || state.Postgame)return;
        if(!state.BotFillSupported || !state.BotSettingsSupported)
        {HostBotPolicyStatus.Text="Restart Splitgate after the collector update to use total-player bot targets.";return;}
        if(settings.AutoRebalance && settings.TotalPlayers>0 && !state.BotTeamBalanceSupported)
        {HostBotPolicyStatus.Text="Restart Splitgate after the collector update to use verified bot team balancing.";return;}
        string context=HostContextKey(state);
        string population=HostingBotPopulationKey(state);
        if(remember || hostingBotAttemptContext!=population)
        {hostingBotAttemptSnapshots.Clear();hostingBotCorrections=2;hostingBotCorrectionUntil=hostControlClock().AddSeconds(10);}
        hostingBotAttemptSnapshots.Add(HostingBotSnapshotKey(state));
        // Pregame has its own temporary spawner/options. A manual choice there
        // still needs restoring after the real gameplay phase starts.
        hostingBotAttemptContext=state.Experience=="Experience.Name.Primary"?population:"";
        var result=await RunHostControl("bots",value:settings.TotalPlayers.ToString(CultureInfo.InvariantCulture),reason:settings.AutoRebalance?"fill:balance:on":"fill:balance:off");
        if(statisticsClosed || HostContextKey(hostControlState)!=context || result==null)return;
        if(result.Status is "verified" or "requested")
        {
            if(remember)
            {
                try {SaveHostingBotSettings(settings);}
                catch(Exception error){HostBotPolicyStatus.Text="Applied this match, but bot settings could not be saved: "+error.Message;}
            }
            else RenderHostingBotPolicy();
        }
        else {hostingBotCorrections=0;HostBotPolicyStatus.Text="Bot filling was not confirmed. No retry for this population was sent; use Fill with bots to try again.";}
    }
    static string HostingBotPopulationKey(HostControlState state)=>HostContextKey(state)+"\n"+string.Join("|",state.Players.Where(p=>!p.IsBot && !p.IsSpectator).OrderBy(p=>p.Id,StringComparer.Ordinal).Select(p=>p.Id+":"+p.ConnectionId+":"+p.TeamId.ToString(CultureInfo.InvariantCulture)));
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
        if(rememberedHostingBots is not {} settings || hostControlBusy || hostingRotationRun!=null || statisticsClosed || hostControlGame==null
            || state.Phase!="match" || state.Experience!="Experience.Name.Primary" || state.Code.Length==0 || state.RuntimeSession.Length==0
            || !state.BotSettingsSupported || !state.BotFillSupported || settings.AutoRebalance && settings.TotalPlayers>0 && !state.BotTeamBalanceSupported || !state.Players.Any(p=>p.IsHost) || !state.Allows("bots"))return;
        if(hostingBotAttemptContext.StartsWith(HostContextKey(state)+"\n",StringComparison.Ordinal) && hostingBotAttemptContext!=HostingBotPopulationKey(state)
            && !settings.NeedsCorrection(state) && state.BotAutoRebalance==settings.AutoRebalance)
        {hostingBotAttemptContext=HostingBotPopulationKey(state);return;}
        if(hostingBotAttemptContext==HostingBotPopulationKey(state))
        {
            // A bounded follow-up requires new native roster evidence after an
            // accepted change. Never resend an unchanged or failed snapshot.
            if(!settings.AutoRebalance || hostingBotCorrections<=0 || hostControlClock()>hostingBotCorrectionUntil
                || !settings.NeedsCorrection(state) || hostingBotAttemptSnapshots.Contains(HostingBotSnapshotKey(state)))return;
            hostingBotCorrections--;
        }
        // Human team/spectator changes matter even with an unchanged total.
        // The native operation balances managed bots after reconciling count.
        await ApplyHostingBots(settings,false);
    }
}
