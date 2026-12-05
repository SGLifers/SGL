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
                StatisticsSetupStatus.Text="Close Splitgate to finish automatic stats setup. SGL will install it automatically, then you can launch the game.";
                return;
            }
            StatisticsSetupStatus.Text="Preparing the stats collector and compatible runtime…";
            string? backup=await Task.Run(()=>StatisticsSetup.EnsureAsync(target,ModCache,ScoreboardFileCapture.DefaultDirectory,handler:modsTransport));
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
