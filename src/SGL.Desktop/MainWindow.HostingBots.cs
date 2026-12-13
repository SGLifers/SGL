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
                HostBotTarget.Text=settings.Count.ToString(CultureInfo.InvariantCulture);
                HostBotAutoBalance.IsChecked=settings.AutoRebalance;
            }
            RenderHostingBotPolicy();
        }
        catch(Exception error){rememberedHostingBots=null;HostBotPolicyStatus.Text=error.Message;}
    }
    void RenderHostingBotPolicy()
    {
        HostBotPolicyStatus.Text=rememberedHostingBots is {} settings
            ? "Saved for future matches: "+settings.Count+" bots · Auto-balance "+(settings.AutoRebalance?"on":"off")+"."
            : "Set bots saves these settings for future hosted matches.";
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
        if(hostControlBusy || hostingRotationRun!=null || !state.Allows("bots"))return;
        string context=HostContextKey(state);
        // Pregame has its own temporary spawner/options. A manual choice there
        // still needs restoring after the real gameplay phase starts.
        hostingBotAttemptContext=state.Experience=="Experience.Name.Primary"?context:"";
        bool supported=state.BotSettingsSupported;
        var result=await RunHostControl("bots",value:settings.Count.ToString(CultureInfo.InvariantCulture),reason:supported?(settings.AutoRebalance?"balance:on":"balance:off"):"");
        if(statisticsClosed || HostContextKey(hostControlState)!=context || result==null)return;
        if(result.Status is "verified" or "requested")
        {
            if(remember && supported)
            {
                try {SaveHostingBotSettings(settings);}
                catch(Exception error){HostBotPolicyStatus.Text="Applied this match, but bot settings could not be saved: "+error.Message;}
            }
            else if(!supported)HostBotPolicyStatus.Text="Applied this match only. Restart Splitgate after the collector update to save bot settings and use auto-balance.";
            else RenderHostingBotPolicy();
        }
        else HostBotPolicyStatus.Text="Bot settings were not confirmed. No automatic retry was sent; use Set bots to try again.";
    }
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
            || !state.BotSettingsSupported || !state.Allows("bots"))return;
        if(hostingBotAttemptContext==HostContextKey(state))return;
        // Mark before dispatch, including uncertain results. Each match gets a
        // single automatic attempt; native Auto Rebalance handles later joins.
        await ApplyHostingBots(settings,false);
    }
}
