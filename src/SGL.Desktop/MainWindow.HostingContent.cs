using System.Windows;

namespace SGL.Desktop;
public partial class MainWindow
{
    void AddHostingContent(object sender,RoutedEventArgs e)
    {
        if(hostingRotationRun!=null||hostingCreation!=null||hostingCreationCompleting||hostControlBusy)return;
        try
        {
            if(store==null)throw new InvalidOperationException("Choose your CloudSave folder in Settings first.");
            var installed=store.Read();
            var dialog=new HostingContentWindow(CurrentHostingRotation,installed){Owner=this};
            if(dialog.ShowDialog()!=true)return;
            HostingEdit(()=>{
                if(dialog.SelectedModes.Any(n=>installed.Modes.Count(m=>m.Name.Equals(n,StringComparison.OrdinalIgnoreCase))>1))throw new InvalidOperationException("Several installed gamemodes share a name. Rename them in Gamemodes before adding them to the rotation.");
                CurrentHostingRotation.AddContent(dialog.SelectedModes,dialog.SelectedMaps,dialog.MapList);
                snapshot=installed;
                SaveHostingRotation("Custom content added to "+dialog.MapList+".");
            });
        }
        catch(Exception error){HostingSpinStatus.Text=error.Message;}
    }
}
