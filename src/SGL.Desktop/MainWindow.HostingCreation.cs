using System.Windows;
using SGL.Core;
namespace SGL.Desktop;
public partial class MainWindow
{
    HostingLobbyCreation? hostingCreation;
    async void HostCreateLobby(object sender,RoutedEventArgs e)=>await CreateHostingLobby();
    async Task CreateHostingLobby()
    {
        if(!HostCreateLobbyButton.IsEnabled || hostingCreation!=null)return;
        try
        {
            var choice=hostingSpinner.Spin(CurrentHostingRotation,snapshot?.Modes.Select(m=>m.Name)??[]);
            var maps=snapshot?.Maps.Where(m=>m.Name.Equals(choice.Map,StringComparison.OrdinalIgnoreCase)).ToArray()??[];
            if(maps.Length>1)throw new InvalidOperationException("More than one installed map has this name. Choose an unambiguous rotation entry.");
            string mode=choice.ModeSelector(snapshot?.Modes.Select(m=>m.Name)??[]);
            hostingResult=choice;HostingSpinMode.Text=choice.SelectionName;HostingSpinMap.Text=choice.Map;
            CopyHostingModeButton.IsEnabled=CopyHostingMapButton.IsEnabled=true;
            var creation=new HostingLobbyCreation(hostControlState,choice,hostControlClock());hostingCreation=creation;
            HostControlStatus.Text=creation.Message;RefreshHostControlButtons();
            var result=await RunHostControl("create",mode,choice.Map,maps.SingleOrDefault()?.Id??"");
            creation.Acknowledge(result);TickHostingCreation();
        }
        catch(Exception error){hostingCreation=null;HostControlStatus.Text=error.Message;RefreshHostControlButtons();}
    }
    void TickHostingCreation()
    {
        if(hostingCreation is not {} creation)return;
        creation.Observe(hostControlState,hostingDetails.LobbyName,hostControlClock());
        HostControlStatus.Text=creation.Message;
        if(creation.Finished)hostingCreation=null;
        RefreshHostControlButtons();
    }
}
