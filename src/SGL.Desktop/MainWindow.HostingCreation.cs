using System.Windows;
using SGL.Core;
namespace SGL.Desktop;
public partial class MainWindow
{
    HostingLobbyCreation? hostingCreation;
    bool hostingCreationCompleting,hostingStartCreatedMatch;
    string? hostingCreationActor;
    Task? hostingCreationCompletion;
    void HostingStartAfterCreateChanged(object sender,RoutedEventArgs e)
    {
        if(!hostingReady)return;
        var prefs=Preferences();prefs["hostingStartAfterCreate"]=HostingStartAfterCreate.IsChecked==true;
        SGL.Core.Json.Atomic(System.IO.Path.Combine(dataRoot,"settings.json"),prefs.ToJsonString());
    }
    void SetHostingCreationStatus(string text)
    {
        HostingCreateStatus.Text=text;HostingCreateStatus.Visibility=text.Length>0?Visibility.Visible:Visibility.Collapsed;
    }
    void RefreshHostingCreationControls()
    {
        if(!hostingReady)return;
        bool lobby=hostingOpenCode.Length>0 || hostingDetails.LobbyCode.Length>0 || hostControlState.Code.Length>0
            || hostControlState.Phase is "lobby" or "match" || hostingDetails.Membership?.State is "host" or "member";
        HostingCreateControls.Visibility=lobby?Visibility.Collapsed:Visibility.Visible;
        bool idle=!hostControlBusy && hostingRotationRun==null && hostingCreation==null && !hostingCreationCompleting && !hostingLobbyBusy && !hostingRecovering;
        HostCreateLobbyButton.IsEnabled=!lobby && idle && hostingActor!=null && !string.IsNullOrWhiteSpace(HostingEndpoint)
            && hostControlGame!=null && hostControlState.Phase=="menu" && hostControlState.CreationSupported && hostControlState.Allows("create");
        HostingStartAfterCreate.IsEnabled=idle;
    }
    async void HostCreateLobby(object sender,RoutedEventArgs e)=>await CreateHostingLobby();
    async Task CreateHostingLobby()
    {
        if(!HostCreateLobbyButton.IsEnabled || hostingCreation!=null || hostingCreationCompleting)return;
        try
        {
            var choice=hostingSpinner.Spin(CurrentHostingRotation,snapshot?.Modes.Select(m=>m.Name)??[]);
            var maps=snapshot?.Maps.Where(m=>m.Name.Equals(choice.Map,StringComparison.OrdinalIgnoreCase)).ToArray()??[];
            if(maps.Length>1)throw new InvalidOperationException("More than one installed map has this name. Choose an unambiguous rotation entry.");
            string mode=choice.ModeSelector(snapshot?.Modes.Select(m=>m.Name)??[]);
            ResetStatisticsChoice();
            hostingStartCreatedMatch=HostingStartAfterCreate.IsChecked==true;hostingCreationActor=hostingActor;
            hostingResult=choice;HostingSpinMode.Text=choice.SelectionName;HostingSpinMap.Text=choice.Map;
            CopyHostingModeButton.IsEnabled=CopyHostingMapButton.IsEnabled=true;
            var creation=new HostingLobbyCreation(hostControlState,choice,hostControlClock());hostingCreation=creation;
            HostControlStatus.Text=creation.Message;SetHostingCreationStatus(creation.Message);RefreshHostControlButtons();RefreshHostingLobbyButtons();
            var result=await RunHostControl("create",mode,choice.Map,maps.SingleOrDefault()?.Id??"");
            creation.Acknowledge(result);TickHostingCreation();
        }
        catch(Exception error){hostingCreation=null;HostControlStatus.Text=error.Message;SetHostingCreationStatus(error.Message);RefreshHostControlButtons();RefreshHostingLobbyButtons();}
    }
    void TickHostingCreation()
    {
        if(hostingCreation is not {} creation)return;
        creation.Observe(hostControlState,hostingDetails.LobbyName,hostControlClock());
        if(hostingCreationCompleting)return;
        HostControlStatus.Text=creation.Message;SetHostingCreationStatus(creation.Message);
        if(creation.Finished)
        {
            if(!creation.Created)hostingCreation=null;
            else
            {
                hostingCreationCompleting=true;
                hostingCreationCompletion=CompleteHostingLobbyCreation(creation,hostControlState,hostingCreationActor,hostingStartCreatedMatch);
            }
        }
        RefreshHostControlButtons();
    }
    async Task CompleteHostingLobbyCreation(HostingLobbyCreation creation,HostControlState created,string? actor,bool start)
    {
        bool Current()=>!statisticsClosed && ReferenceEquals(hostingCreation,creation) && hostingActor==actor
            && HostContextKey(hostControlState)==HostContextKey(created) && hostControlState.Phase=="lobby"
            && hostingDetails.LobbyCode==created.Code;
        try
        {
            if(!Current())throw new InvalidOperationException("Lobby ownership changed before announcement. No match was started.");
            HostingCollectStats.IsChecked=true;
            SetHostingCreationStatus("Lobby created. Announcing in Discord…");
            if(!await SendHostingAnnouncement("open"))
            {SetHostingCreationStatus("Lobby created, but its Discord announcement was not confirmed. Use Open Lobby to retry; the match was not started.");return;}
            if(!Current() || hostingOpenCode!=created.Code)throw new InvalidOperationException("The lobby changed after announcement. No match was started.");
            SetHostingCreationStatus("Lobby announced. Preparing stats…");
            await (hostControlStatsArm??ArmHostControlStatistics)(actor!,created.Code,CancellationToken.None);
            if(!Current())throw new InvalidOperationException("The lobby changed while preparing stats. No start request was sent.");
            if(!start){SetHostingCreationStatus("Lobby created and announced. Stats enabled.");return;}
            hostingCreation=null;
            var result=await RunHostControl("start");
            SetHostingCreationStatus(result is {Status:"requested" or "verified"}
                ?"Lobby announced, stats enabled. Match start requested.":result?.Message??"Lobby announced. Match start was not confirmed; check the game before trying again.");
        }
        catch(Exception error){if(!statisticsClosed)SetHostingCreationStatus(error.Message);}
        finally
        {
            if(ReferenceEquals(hostingCreation,creation))hostingCreation=null;
            hostingCreationCompleting=false;
            RefreshHostControlButtons();RefreshHostingLobbyButtons();
        }
    }
}
