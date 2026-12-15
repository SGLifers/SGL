using System.Windows;
using SGL.Core;

namespace SGL.Desktop;

public partial class MainWindow
{
    HostingMatchRotation? hostingRotationRun;
    StatisticsLastMatch? rotationLastMatch;
    string rotationObservedMatch="",rotationObservedContext="";
    string rotationCurrentMatch="";
    DateTimeOffset rotationCurrentSince;
    DateTimeOffset rotationObservedAt,rotationCaptureAfter;
    bool rotationTickBusy,rotationSkipCurrentStats,rotationPostgameSeen;
    void RefreshRotationButtons()
    {
        if(!hostingReady || HostingNextMatchButton==null)return;
        bool busy=hostingRotationRun!=null || hostingCreation!=null || hostingCreationCompleting;
        HostingAutoRotate.IsEnabled=hostControlState.RotationSupported || busy || HostingAutoRotate.IsChecked==true;
        HostingShuffleTeams.IsEnabled=!hostControlBusy && !busy;
        HostingNextMatchButton.IsEnabled=!busy && !hostControlBusy && hostControlGame!=null && hostControlState.RotationSupported && hostControlState.Code.Length>0
            && (hostControlState.Phase=="lobby" && hostControlState.Allows("select") || hostControlState.Phase=="match" && (hostControlState.Postgame?hostControlState.Allows("return"):hostControlState.Allows("end")));
        HostingCancelRotationButton.IsEnabled=hostingRotationRun!=null || hostingCreation==null && HostingAutoRotate.IsChecked==true;
        HostingSpinButton.IsEnabled=!busy && !hostingLobbyBusy;
        HostingPreset.IsEnabled=!busy;
    }
    void StopHostingRotation(string message,bool automaticOff=false)
    {
        if(hostingRotationRun!=null)hostControlCancel?.Cancel();
        hostingRotationRun?.Stop(message);hostingRotationRun=null;
        rotationObservedMatch=rotationObservedContext="";rotationPostgameSeen=false;
        if(automaticOff && HostingAutoRotate!=null)HostingAutoRotate.IsChecked=false;
        if(HostingRotationStatus!=null)HostingRotationStatus.Text=message;
        RefreshHostControlButtons();
    }
    void HostingAutoRotateChanged(object sender,RoutedEventArgs e)
    {
        try {var prefs=Preferences();prefs["hostingAutoRotate"]=HostingAutoRotate.IsChecked==true;SGL.Core.Json.Atomic(Path.Combine(dataRoot,"settings.json"),prefs.ToJsonString());}
        catch(Exception error){HostingRotationStatus.Text="Rotation choice could not be saved: "+error.Message;}
        // Arming future automatic cycles must not cancel an already requested
        // manual transition. Unchecking still explicitly cancels rotation.
        if(hostingRotationRun!=null && HostingAutoRotate.IsChecked==true){RefreshRotationButtons();return;}
        StopHostingRotation(HostingAutoRotate.IsChecked==true?"Automatic rotation armed for the next completed match. Keep SGL open.":"Automatic rotation off.");
        _=TickHostingRotation();
    }
    void HostingCancelRotation(object sender,RoutedEventArgs e)=>StopHostingRotation("Rotation cancelled. Already sent game actions cannot be undone.",true);
    async void HostingNextMatch(object sender,RoutedEventArgs e)
    {
        if(!HostingNextMatchButton.IsEnabled)return;
        if(hostControlState.Phase=="match" && !hostControlState.Postgame
            && MessageBox.Show(this,"End this match and start the next SpinGate selection for everyone? The interrupted match will not count as completed stats.","Next match",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        try
        {
            BeginHostingRotation(false);
            await TickHostingRotation();
        }
        catch(Exception error){StopHostingRotation(error.Message,true);}
    }
    void BeginHostingRotation(bool automatic)
    {
        if(hostingRotationRun!=null || hostingCreation!=null || hostingCreationCompleting || hostControlBusy)return;
        // Automatic mode always draws another matchup; manual Next uses the displayed spin.
        if(automatic || hostingResult==null)
        {
            hostingResult=hostingSpinner.Spin(CurrentHostingRotation,snapshot?.Modes.Select(m=>m.Name)??[]);
            HostingSpinMode.Text=hostingResult.SelectionName;HostingSpinMap.Text=hostingResult.Map;
            CopyHostingModeButton.IsEnabled=CopyHostingMapButton.IsEnabled=true;
        }
        var result=hostingResult!;
        var maps=snapshot?.Maps.Where(m=>m.Name.Equals(result.Map,StringComparison.OrdinalIgnoreCase)).ToArray()??[];
        if(maps.Length>1)throw new InvalidOperationException("More than one installed map has this name. Rename the map or choose an unambiguous rotation entry.");
        rotationSkipCurrentStats=hostControlState.Phase=="lobby" && !automatic || hostControlState.Phase=="match" && !hostControlState.Postgame && !automatic;
        rotationCaptureAfter=automatic?rotationObservedAt:rotationCurrentMatch==HostContextKey(hostControlState)?rotationCurrentSince:hostControlClock();
        hostingRotationRun=new(hostControlState,result,maps.SingleOrDefault()?.Id??"",hostControlClock(),result.ModeSelector(snapshot?.Modes.Select(m=>m.Name)??[]));
        rotationObservedMatch="";rotationPostgameSeen=false;
        RefreshHostControlButtons();
    }
    async Task TickHostingRotation()
    {
        if(rotationTickBusy || statisticsClosed || hostingCreationCompleting || hostControlBusy)return;
        rotationTickBusy=true;
        try
        {
            var state=hostControlState;var now=hostControlClock();
            if((hostingRotationRun!=null || HostingAutoRotate.IsChecked==true) && (hostKickPending!=null || hostAutoKick.HoldRotation(state))){HostingRotationStatus.Text="Waiting for postgame moderation…";return;}
            if(state.Phase=="match" && rotationCurrentMatch!=HostContextKey(state))
            {rotationCurrentMatch=HostContextKey(state);rotationCurrentSince=now;}
            if(hostingRotationRun==null && HostingAutoRotate.IsChecked==true)
            {
                string context=state.RuntimeSession+"\n"+state.Instance+"\n"+state.Code;
                if(rotationObservedContext.Length>0 && state.Phase is "match" or "lobby" && state.Code.Length>0 && rotationObservedContext!=context)
                {StopHostingRotation("The hosting session changed. Automatic rotation off.",true);return;}
                if(state.Phase=="match" && !state.Postgame && state.Code.Length>0 && state.RotationSupported)
                {
                    if(rotationObservedMatch!=state.State || rotationObservedContext!=context)
                    {rotationObservedMatch=state.State;rotationObservedContext=context;rotationObservedAt=now;rotationPostgameSeen=false;}
                }
                else if(state.Phase=="match" && state.Postgame && rotationObservedMatch==state.State && rotationObservedContext==context)
                    rotationPostgameSeen=true;
                if(rotationPostgameSeen && (state.Postgame || state.Phase=="lobby") && rotationObservedContext==context)
                    BeginHostingRotation(true);
            }
            var run=hostingRotationRun;if(run==null)return;
            bool collecting=HostingCollectStats.IsChecked==true && hostingOpenCode.Length>0;
            bool captured=rotationSkipCurrentStats || !collecting || statisticsCollection?.Activity.Phase=="waiting_match"
                && rotationLastMatch is {CaptureState:"attached"} last && last.RecordedAt>=rotationCaptureAfter;
            string? action=run.Next(state,now,captured);
            HostingRotationStatus.Text=run.Message;
            if(action!=null)
            {
                var response=await RunHostControl(action,action=="select"?run.ModeSelector:"",action=="select"?run.Choice.Map:"",action=="select"?run.MapFileId:"");
                if(!ReferenceEquals(hostingRotationRun,run))return;
                run.Acknowledge(action,response??new("unconfirmed","The game context changed. Rotation stopped; no action was retried."));
                HostingRotationStatus.Text=run.Message;
            }
            if(run.Finished)
            {
                hostingRotationRun=null;hostingResult=null;
                rotationCurrentMatch="";
                HostingSpinMode.Text="Ready to spin";HostingSpinMap.Text="—";
                CopyHostingModeButton.IsEnabled=CopyHostingMapButton.IsEnabled=false;
                if(run.Stage=="stopped")HostingAutoRotate.IsChecked=false;
            }
            RefreshHostControlButtons();
        }
        catch(Exception error){StopHostingRotation(error.Message,true);}
        finally {rotationTickBusy=false;}
    }
}
