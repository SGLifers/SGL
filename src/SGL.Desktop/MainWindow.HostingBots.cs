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
        string context=HostContextKey(state);
        // Pregame has its own temporary spawner/options. A manual choice there
        // still needs restoring after the real gameplay phase starts.
        hostingBotAttemptContext=state.Experience=="Experience.Name.Primary"?HostingBotPopulationKey(state):"";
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
        else HostBotPolicyStatus.Text="Bot filling was not confirmed. No retry for this population was sent; use Fill with bots to try again.";
    }
    static string HostingBotPopulationKey(HostControlState state)=>HostContextKey(state)+"\n"+state.Players.Count(p=>!p.IsBot && !p.IsSpectator);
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
        if(rememberedHostingBots is not {} settings || hostControlBusy || hostingRotationRun!=null || statisticsClosed || hostControlGame==null
            || state.Phase!="match" || state.Experience!="Experience.Name.Primary" || state.Code.Length==0 || state.RuntimeSession.Length==0
            || !state.BotSettingsSupported || !state.BotFillSupported || !state.Players.Any(p=>p.IsHost) || !state.Allows("bots"))return;
        if(hostingBotAttemptContext==HostingBotPopulationKey(state))return;
        // Reconcile once when the number of active humans changes. Mark before
        // dispatch so uncertain results are not retried on every poll. Native
        // Auto Rebalance distributes bots without moving human players.
        await ApplyHostingBots(settings,false);
    }
}
