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
        HostingAutoKickSettings settings=new();string? issue=null;
        try {settings=HostingAutoKickSettings.Read(Preferences()["hostingAutoKick"]);}
        catch(Exception e){issue=e.Message;}
        HostAutoIdleEnabled.IsChecked=settings.IdleEnabled;HostAutoXpEnabled.IsChecked=settings.XpEnabled;
        HostAutoIdleSeconds.Text=settings.IdleSeconds.ToString(CultureInfo.InvariantCulture);
        HostAutoXpPercent.Text=settings.PercentBelowAverage.ToString(CultureInfo.InvariantCulture);
        HostAutoXpMaximum.Text=settings.MaxXpKicks.ToString(CultureInfo.InvariantCulture);
        hostAutoKickSettings=settings;hostAutoKick=new(settings);hostAutoKickFormError=issue;HostAutoKickStatus.Text=issue??((settings.IdleEnabled||settings.XpEnabled)?"Rules saved. Waiting for verified game observations.":"Automatic kicks are off.");
    }
    void HostDisableAutoKickRules(object sender,RoutedEventArgs e)
    {
        // Stop unsent actions even if saving preferences fails or form fields
        // are temporarily invalid. Already delivered kicks cannot be undone.
        hostAutoKickSettings=hostAutoKickSettings with {IdleEnabled=false,XpEnabled=false};hostAutoKick=new(hostAutoKickSettings);
        HostAutoIdleEnabled.IsChecked=HostAutoXpEnabled.IsChecked=false;hostAutoKickFormError=null;HostAutoKickStatus.Text="Automatic kicks are off.";
        try {var prefs=Preferences();prefs["hostingAutoKick"]=hostAutoKickSettings.ToJson();SGL.Core.Json.Atomic(Path.Combine(dataRoot,"settings.json"),prefs.ToJsonString());}
        catch(Exception error){HostAutoKickStatus.Text=hostAutoKickFormError="Rules disabled for this session; saving failed: "+error.Message;}
    }
    void HostApplyAutoKickRules(object sender,RoutedEventArgs e)
    {
        try
        {
            int Read(string text)=>int.Parse(text,NumberStyles.None,CultureInfo.InvariantCulture);
            var settings=new HostingAutoKickSettings(HostAutoIdleEnabled.IsChecked==true,Read(HostAutoIdleSeconds.Text),HostAutoXpEnabled.IsChecked==true,Read(HostAutoXpPercent.Text),Read(HostAutoXpMaximum.Text));
            settings.Validate();var prefs=Preferences();prefs["hostingAutoKick"]=settings.ToJson();
            SGL.Core.Json.Atomic(Path.Combine(dataRoot,"settings.json"),prefs.ToJsonString());hostAutoKickSettings=settings;hostAutoKick=new(settings);hostAutoKickFormError=null;
            HostAutoKickStatus.Text=settings.IdleEnabled||settings.XpEnabled?"Rules applied. Inactivity monitoring starts now; XP checks start with the next full match.":"Automatic kicks are off.";
        }
        catch(Exception error)
        {
            HostAutoIdleEnabled.IsChecked=hostAutoKickSettings.IdleEnabled;HostAutoXpEnabled.IsChecked=hostAutoKickSettings.XpEnabled;
            HostAutoKickStatus.Text=hostAutoKickFormError=(error is FormatException or OverflowException?"Enter whole numbers for all thresholds.":error.Message)+" Rules were not changed.";
        }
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
