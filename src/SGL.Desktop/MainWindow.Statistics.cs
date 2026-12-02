using System.Text.Json.Nodes;
using System.Windows;
using System.Diagnostics;
using System.Windows.Threading;
using System.Windows.Media;
using SGL.Core;
using StatisticsHealth = SGL.Core.StatisticsStatus;
namespace SGL.Desktop;

public partial class MainWindow
{
    StatisticsCollection? statisticsCollection;
    int statisticsGeneration;
    readonly Dictionary<string,bool> statisticsOpenChoices=[];
    readonly StatisticsGameProbe statisticsProbe = new();
    DispatcherTimer? statisticsStatusTimer;
    bool statisticsStatusBusy, statisticsClosed;
    int statisticsViewGeneration;
    void InitializeStatistics()
    {
        bool uploads=(bool?)SGL.Core.Json.Read(Modes.Resource("statistics-service.json"))["scoreboardUploadsEnabled"]==true;
        if(uploads)
        {
            HostingCollectStats.ToolTip="Collect game-log stats and supported postgame scoreboard stats for this lobby. Discord aliases are resolved by the community statistics service.";
            StatisticsSetupStatus.Text="With Collect stats enabled, supported scoreboard columns are submitted to community statistics. Raw diagnostics and combined match records stay on this PC. Close Splitgate before installing or updating the collector.";
        }
        try
        {
            // Repair existing installations on app update as well as preparing a
            // fresh setup. --data keeps desktop checks inside their own fixture.
            Directory.CreateDirectory(Path.Combine(dataRoot,"ScoreboardPoC"));
        }
        catch(Exception error) when(error is IOException or UnauthorizedAccessException)
        {
            StatisticsSetupStatus.Text="The scoreboard output folder could not be created. Check your SGL data folder permissions, then restart SGL.";
        }
        if(Arg("--native-counter-pilot")!=null)
            StatisticsSetupStatus.Text+=" Native counter pilot enabled: experimental per-context samples stay local and are excluded from public totals.";
        StatisticsLogPath.Text=(string?)Preferences()["statisticsLogPath"] ?? StatisticsCollection.DefaultLog;
        statisticsStatusTimer = new DispatcherTimer { Interval=TimeSpan.FromSeconds(3) };
        statisticsStatusTimer.Tick += async (_,_)=>await RefreshStatisticsView();
        Loaded += async (_,_)=> { statisticsStatusTimer.Start(); await RefreshStatisticsView(); };
        Closed+=(_,_)=>{statisticsClosed=true;statisticsViewGeneration++;statisticsStatusTimer.Stop();StopStatistics();};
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
            _=Dispatcher.InvokeAsync(()=>{if(generation==statisticsGeneration && !statisticsClosed)_=RefreshStatisticsView();});
        },scoreboardUploadsEnabled:(bool?)service["scoreboardUploadsEnabled"]==true,nativeCounterPilot:Arg("--native-counter-pilot")!=null);
        statisticsCollection.Start();StatisticsStatus.Text="Stats session armed. Waiting for verified hosting evidence…";
        _=RefreshStatisticsView();
    }
    void StopStatistics()
    {
        statisticsGeneration++;var old=statisticsCollection;statisticsCollection=null;
        if(old!=null)_=Task.Run(async()=>await old.DisposeAsync());
        statisticsViewGeneration++;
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
        _=RefreshStatisticsView();
    }
    async void RefreshStatisticsStatus(object sender,RoutedEventArgs e)=>await RefreshStatisticsView();
    void ShowStatisticsSetup(object sender,RoutedEventArgs e) { SettingsTab.IsSelected=true; StatisticsLogPath.BringIntoView(); }
    async void ResumeStatistics(object sender,RoutedEventArgs e)
    {
        if(hostingOpenCode.Length==0 || hostingAnnouncementId==null || hostingActor==null)return;
        var session=Session(LibraryRoot).Load();
        if((string?)session?["user"]?["id"]!=hostingActor || (string?)session?["token"] is not string token)return;
        StatisticsResumeButton.IsEnabled=false;
        var old=statisticsCollection; statisticsGeneration++;statisticsViewGeneration++;statisticsCollection=null;
        if(old!=null)try {await old.DisposeAsync();}catch{ }
        if((string?)Session(LibraryRoot).Load()?["token"]!=token || hostingOpenCode.Length==0){StatisticsResumeButton.IsEnabled=true;return;}
        try { HostingCollectStats.IsChecked=true; StartStatistics(hostingActor,token); SaveHostingRecovery(); }
        catch { StatisticsStatus.Text="Collection could not start. Check the statistics game log in Settings."; }
        finally { StatisticsResumeButton.IsEnabled=true; await RefreshStatisticsView(); }
    }
    async Task RefreshStatisticsView()
    {
        if(statisticsStatusBusy || statisticsClosed)return;
        statisticsStatusBusy=true;
        int generation=statisticsViewGeneration;
        string? actor=hostingActor, folder=modStore?.Root;
        var collection=statisticsCollection;
        try
        {
            var result=await Task.Run(()=>{
                var game=statisticsProbe.Read(folder);
                return (Queue:StatisticsHealth.ReadQueue(dataRoot,actor),Collector:StatisticsHealth.Collector(folder,ScoreboardFileCapture.DefaultDirectory,game));
            });
            if(statisticsClosed || generation!=statisticsViewGeneration || actor!=hostingActor || collection!=statisticsCollection)return;
            var queue=result.Queue;
            var activity=collection?.Activity ?? new StatisticsActivity("inactive",hostingOpenCode.Length>0?"Collection paused. Resume to collect subsequent matches.":"Collection is not running. Open a lobby with Collect stats enabled to start.");
            StatisticsStatus.Text=activity.Message;
            StatisticsStatus.Foreground=new SolidColorBrush(activity.Phase=="faulted"?Color.FromRgb(255,201,154):activity.Phase=="collecting"?Color.FromRgb(123,228,189):Color.FromRgb(243,190,79));
            StatisticsCollectorStatus.Text=result.Collector.Summary;
            StatisticsCollectorDetail.Text=result.Collector.Detail;
            StatisticsUploadStatus.Text=actor==null?"Sign in to view your upload queue.":$"{queue.Pending} queued · {queue.Processing} awaiting publication · {queue.Published} published";
            bool running=collection!=null && activity.Phase is not ("faulted" or "inactive");
            StatisticsUploadDetail.Text=queue.Retrying>0?$"{queue.Retrying} waiting to retry"+(queue.NextRetry is { } next?$" · next attempt {next.ToLocalTime():t}":"")+(running?".":". Uploads resume with collection."):
                !running && queue.Pending+queue.Processing>0?"Last known receipts. Resume collection to send queued data and refresh publication status.":"Counts are observations; a match can have a log and a scoreboard upload.";
            if(queue.LastMatch is { } last)
            {
                StatisticsLastMatch.Text=$"{StatisticsHealth.Mode(last.Mode)} · {StatisticsHealth.Map(last.Map)} · Recorded {last.RecordedAt.ToLocalTime():g}";
                string capture=last.CaptureState switch {"attached"=>"Scoreboard saved locally","capturing" or "pending"=>"Scoreboard capture pending","unavailable"=>"Scoreboard unavailable","rejected"=>"Scoreboard rejected","cancelled"=>"Scoreboard capture cancelled",_=>"No final scoreboard requested"};
                static string Delivery(string state)=>state switch {"published"=>"published","received"=>"awaiting publication","pending"=>"queued","auth_blocked"=>"sign-in required","rejected"=>"rejected","needs_review"=>"needs review",_=>"not queued"};
                StatisticsLastMatchDetail.Text=$"{capture} · Log: {Delivery(last.LogDelivery)} · Scoreboard: {Delivery(last.ScoreboardDelivery)}";
            }
            else { StatisticsLastMatch.Text="No local matches for this account yet."; StatisticsLastMatchDetail.Text=""; }
            var attention=new List<string>();
            if(queue.Blocked>0)attention.Add($"{queue.Blocked} uploads paused. Check Discord sign-in, host permissions or whether the stats service is paused.");
            if(queue.Rejected+queue.Review>0)attention.Add($"Upload history: {queue.Rejected} rejected · {queue.Review} requiring administrator review.");
            if(queue.Unreadable>0)attention.Add($"{queue.Unreadable} local journals could not be read. Queue counts may be incomplete.");
            if(queue.LastMatch?.CaptureState is "unavailable" or "rejected")attention.Add("The last scoreboard could not be captured. Check collector readiness and the local match record.");
            StatisticsAttention.Text=string.Join(" ",attention); StatisticsAttention.Visibility=attention.Count>0?Visibility.Visible:Visibility.Collapsed;
            StatisticsResumeButton.Visibility=hostingOpenCode.Length>0 && hostingAnnouncementId!=null && !running?Visibility.Visible:Visibility.Collapsed;
            StatisticsResumeButton.Content=HostingCollectStats.IsChecked==true?"Resume collection":"Start collection";
        }
        catch { if(!statisticsClosed && actor==hostingActor){StatisticsAttention.Text="Collection status could not be read. Existing results have been kept.";StatisticsAttention.Visibility=Visibility.Visible;} }
        finally {statisticsStatusBusy=false;}
    }
}
