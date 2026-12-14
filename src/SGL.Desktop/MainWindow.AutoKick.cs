using System.Globalization;
using System.Windows;
using SGL.Core;

namespace SGL.Desktop;

public partial class MainWindow
{
    HostingAutoKick hostAutoKick=new(new());
    readonly Queue<string> hostAutoKickEvents=[];
    HostingAutoKickSettings hostAutoKickSettings=new();
    string? hostAutoKickFormError;
    void InitializeHostAutoKick()
    {
        hostAutoKickSettings=HostingAutoKickSettings.Read(Preferences()["hostingAutoKick"]);
        hostAutoKick=new(hostAutoKickSettings);
        HostAutoZeroEnabled.IsChecked=hostAutoKickSettings.Enabled;
        HostAutoKickStatus.Text=hostAutoKickSettings.Enabled?"Zero-kill rule enabled for observed matches.":"Automatic kicks are off.";
    }
    void HostApplyAutoKickRules(object sender,RoutedEventArgs e)
    {
        hostAutoKickSettings=new(HostAutoZeroEnabled.IsChecked==true);hostAutoKick=new(hostAutoKickSettings);
        hostAutoKickFormError=null;
        try {var prefs=Preferences();prefs["hostingAutoKick"]=hostAutoKickSettings.ToJson();SGL.Core.Json.Atomic(Path.Combine(dataRoot,"settings.json"),prefs.ToJsonString());}
        catch(Exception error){hostAutoKickFormError="Session choice applied; saving failed: "+error.Message;}
        HostAutoKickStatus.Text=hostAutoKickSettings.Enabled?"Zero-kill rule enabled for observed matches.":"Automatic kicks are off.";
    }
    async Task EnforceHostAutoKick()
    {
        var state=hostControlState;hostAutoKick.Observe(state,hostControlClock());HostAutoKickStatus.Text=hostAutoKickFormError??hostAutoKick.Status;
        if(statisticsClosed || hostControlBusy || hostKickPending!=null || hostingRotationRun is {Stage:not "postgame"} || hostControlGame==null)return;
        var decision=hostAutoKick.Next(state);if(decision==null)return;
        var player=state.Players.FirstOrDefault(p=>p.Id==decision.PlayerId && p.ConnectionId==decision.ConnectionId);
        if(player==null)return;
        var result=await RunHostControl("kick",player.Id,player.ConnectionId,decision.WireReason);
        string outcome=result?.Status??"cancelled";
        hostAutoKickEvents.Enqueue(hostControlClock().ToLocalTime().ToString("HH:mm:ss",CultureInfo.InvariantCulture)+" · "+outcome+" · "+decision.Description);
        while(hostAutoKickEvents.Count>8)hostAutoKickEvents.Dequeue();HostAutoKickEvents.ItemsSource=hostAutoKickEvents.Reverse().ToArray();
    }
}
