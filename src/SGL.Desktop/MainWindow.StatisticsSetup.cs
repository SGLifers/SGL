using SGL.Core;

namespace SGL.Desktop;

public partial class MainWindow
{
    string? statisticsSetupCheckedRoot, statisticsSetupPendingRoot;
    DateTime statisticsSetupRetry, statisticsSetupRecheck;
    bool statisticsSetupPending, statisticsSetupError;

    async Task EnsureStatisticsSetup()
    {
        if (statisticsClosed || modsBusy || modStore == null || Arg("--no-mod-refresh") != null
            || statisticsSetupCheckedRoot == modStore.Root && DateTime.UtcNow<statisticsSetupRecheck || DateTime.UtcNow < statisticsSetupRetry) return;
        if(statisticsSetupPending && statisticsSetupPendingRoot==modStore.Root && (modGameRunning??Modes.GameRunning)()) return;
        var target = modStore;
        modsBusy = true;
        ModsWorkspace.IsEnabled = false; GameFolderControls.IsEnabled = false;
        UpdateNavigationBusy(); UpdateModButtons();
        try
        {
            if (await Task.Run(target.LocalScoreboardCurrent))
            {
                statisticsSetupCheckedRoot=target.Root;statisticsSetupRecheck=DateTime.UtcNow.AddMinutes(5);statisticsSetupPending=statisticsSetupError=false;
                StatisticsSetupStatus.Text="Stats collector and runtime are up to date.";
                return;
            }
            if ((modGameRunning ?? Modes.GameRunning)())
            {
                statisticsSetupPending=true;statisticsSetupPendingRoot=target.Root;
                StatisticsSetupStatus.Text="Close Splitgate and leave SGL open. Stats setup will finish automatically.";
                return;
            }
            StatisticsSetupStatus.Text="Checking and repairing stats files automatically…";
            string? backup=await Task.Run(()=>StatisticsSetup.EnsureAsync(target,ModCache,System.IO.Path.Combine(dataRoot,"ScoreboardPoC"),handler:modsTransport));
            statisticsSetupCheckedRoot=target.Root;statisticsSetupRecheck=DateTime.UtcNow.AddMinutes(5);statisticsSetupPending=statisticsSetupError=false;
            StatisticsSetupStatus.Text=backup==null?"Stats setup is up to date.":"Stats setup is ready. Changes apply on the next game launch. Backup: "+backup;
        }
        catch (Exception error)
        {
            statisticsSetupError=true;statisticsSetupRetry=DateTime.UtcNow.AddMinutes(1);
            StatisticsSetupStatus.Text="Automatic stats setup could not finish. "+error.Message;
        }
        finally
        {
            modsBusy=false;ModsWorkspace.IsEnabled=true;GameFolderControls.IsEnabled=true;
            RefreshModRows(preserveConfiguration:true);UpdateNavigationBusy();UpdateModButtons();
        }
    }
}
