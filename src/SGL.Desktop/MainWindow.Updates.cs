using System.Windows.Threading;
using SGL.Core;

namespace SGL.Desktop;

public partial class MainWindow
{
    bool checkingUpdates;
    DateTime nextAutomaticUpdate=DateTime.UtcNow.AddMinutes(30);
    (UpdateRelease Release,string Package,string Envelope)? pendingAutomaticUpdate;
    bool CanApplyAutomaticUpdate => !dirty && invalid.Count==0 && !libraryBusy && !modsBusy && !modConfigDirty
        && hostingAnnouncementRequest==null && hostingOpenCode.Length==0 && statisticsCollection==null && statisticsStopping.IsCompleted
        && !(modGameRunning??Modes.GameRunning)();

    void InitializeAutomaticUpdates()
    {
        var timer=new DispatcherTimer {Interval=TimeSpan.FromMinutes(1)};
        timer.Tick+=async (_,_)=>
        {
            if(AutoUpdate.IsChecked!=true || Arg("--no-update")!=null || checkingUpdates || statisticsClosed) return;
            if(pendingAutomaticUpdate!=null?CanApplyAutomaticUpdate:DateTime.UtcNow>=nextAutomaticUpdate) await CheckUpdate(false);
        };
        Loaded+=(_,_)=>timer.Start();
        Closed+=(_,_)=>timer.Stop();
    }
}
