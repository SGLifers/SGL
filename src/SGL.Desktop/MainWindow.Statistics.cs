using System.Text.Json.Nodes;
using System.Windows;
using System.Diagnostics;
using SGL.Core;
namespace SGL.Desktop;

public partial class MainWindow
{
    StatisticsCollection? statisticsCollection;
    int statisticsGeneration;
    readonly Dictionary<string,bool> statisticsOpenChoices=[];
    void InitializeStatistics()
    {
        bool uploads=(bool?)SGL.Core.Json.Read(Modes.Resource("statistics-service.json"))["scoreboardUploadsEnabled"]==true;
        if(uploads)
        {
            HostingCollectStats.ToolTip="Collect game-log stats and supported postgame scoreboard stats for this lobby. Discord aliases are resolved by the community statistics service.";
            StatisticsSetupStatus.Text="With Collect stats enabled, supported scoreboard columns are submitted to community statistics. Raw diagnostics and combined match records stay on this PC. Close Splitgate before installing or updating the collector.";
        }
        StatisticsLogPath.Text=(string?)Preferences()["statisticsLogPath"] ?? StatisticsCollection.DefaultLog;
        Closed+=(_,_)=>StopStatistics();
    }
    void StatisticsPathSaved(object sender,RoutedEventArgs e)
    {
        if(!hostingReady)return;
        try
        {
            string path=Path.GetFullPath(StatisticsLogPath.Text.Trim());
            var prefs=Preferences();prefs["statisticsLogPath"]=path;SGL.Core.Json.Atomic(Path.Combine(dataRoot,"settings.json"),prefs.ToJsonString());
            StatisticsStatus.Text="Log location saved for the next lobby.";
        }
        catch{StatisticsStatus.Text="Choose a valid game log path.";}
    }
    void StartStatistics(string actor,string token)
    {
        if(statisticsCollection!=null)return;
        int generation=++statisticsGeneration;
        var service=SGL.Core.Json.Read(Modes.Resource("statistics-service.json"));
        string endpoint=(string?)service["apiUrl"] ?? "";
        statisticsCollection=new StatisticsCollection(dataRoot,actor,token,endpoint,StatisticsLogPath.Text,text=>
        {
            if(Dispatcher.HasShutdownStarted)return;
            _=Dispatcher.InvokeAsync(()=>{if(generation==statisticsGeneration)StatisticsStatus.Text=text+(string.IsNullOrWhiteSpace(endpoint)?" Results stay local until the stats service is configured.":"");});
        },scoreboardUploadsEnabled:(bool?)service["scoreboardUploadsEnabled"]==true);
        statisticsCollection.Start();StatisticsStatus.Text="Stats session armed. Waiting for verified hosting evidence…";
    }
    void StopStatistics()
    {
        statisticsGeneration++;var old=statisticsCollection;statisticsCollection=null;
        if(old!=null)_=Task.Run(async()=>await old.DisposeAsync());
    }
    async void InstallScoreboardCollector(object sender,RoutedEventArgs e)
    {
        if(modStore==null){StatisticsSetupStatus.Text="Choose the Splitgate game folder above first.";return;}
        if(!CanLeaveModConfiguration())return;
        InstallScoreboardCollectorButton.IsEnabled=false;
        try
        {
            await ModOperation(target=>Task.Run(target.InstallLocalScoreboard));
            StatisticsSetupStatus.Text=ModsStatus.Text;
        }
        finally {InstallScoreboardCollectorButton.IsEnabled=true;}
    }
    void OpenLocalMatches(object sender,RoutedEventArgs e)
    {
        try
        {
            string folder=Path.Combine(dataRoot,"Statistics");
            if(hostingActor!=null)folder=Path.Combine(folder,StatisticsLog.Hash(hostingActor),"Matches");
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo(folder){UseShellExecute=true});
        }
        catch {StatisticsSetupStatus.Text="Local match records could not be opened.";}
    }
    void ResetStatisticsChoice()
    {
        StopStatistics();statisticsOpenChoices.Clear();HostingCollectStats.IsChecked=true;
        StatisticsStatus.Text="Collect stats is enabled by default for a new lobby.";
    }
}
