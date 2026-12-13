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
    bool statisticsWanted;
    DateTime statisticsRestartAfter;
    Task statisticsStopping=Task.CompletedTask;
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
            StatisticsSetupStatus.Text="With Collect stats enabled, supported scoreboard columns are submitted to community statistics. Raw diagnostics and combined match records stay on this PC. The collector and compatible runtime install automatically when Splitgate is closed.";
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
        StatisticsSetupStatus.Text+=" The updated collector also submits assists, shots, hits, precision hits, reloads and portal counts. Memory diagnostics stay local.";
        StatisticsLogPath.Text=(string?)Preferences()["statisticsLogPath"] ?? StatisticsCollection.DefaultLog;
        statisticsStatusTimer = new DispatcherTimer { Interval=TimeSpan.FromSeconds(3) };
        statisticsStatusTimer.Tick += async (_,_)=> { _=EnsureStatisticsSetup(); await RetryStatisticsSession(); await RefreshStatisticsView(); await RefreshHostingGameDetails(); };
        Loaded += async (_,_)=> { statisticsStatusTimer.Start(); _=EnsureStatisticsSetup(); await RefreshStatisticsView(); };
        Closed+=(_,_)=>{statisticsClosed=true;statisticsViewGeneration++;statisticsStatusTimer.Stop();CloseHostingEvents();StopStatistics();};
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
        statisticsWanted=true;
        int generation=++statisticsGeneration;
        var service=SGL.Core.Json.Read(Modes.Resource("statistics-service.json"));
        string endpoint=(string?)service["apiUrl"] ?? "";
        statisticsCollection=new StatisticsCollection(dataRoot,actor,token,endpoint,StatisticsLogPath.Text,text=>
        {
            if(Dispatcher.HasShutdownStarted)return;
            _=Dispatcher.InvokeAsync(()=>{if(generation==statisticsGeneration && !statisticsClosed)_=RefreshStatisticsView();});
        },scoreboardUploadsEnabled:(bool?)service["scoreboardUploadsEnabled"]==true,nativeCounterPilot:true);
        statisticsCollection.Start();StatisticsStatus.Text="Stats session armed. Waiting for verified hosting evidence…";
        _=RefreshStatisticsView();
    }
    void StopStatistics()
    {
        statisticsWanted=false;
        statisticsGeneration++;var old=statisticsCollection;statisticsCollection=null;
        if(old!=null)statisticsStopping=Task.WhenAll(statisticsStopping,Task.Run(async()=>await old.DisposeAsync()));
        statisticsViewGeneration++;
    }
    async void InstallScoreboardCollector(object sender,RoutedEventArgs e)
    {
        statisticsSetupCheckedRoot=null;statisticsSetupRetry=DateTime.MinValue;
        await EnsureStatisticsSetup();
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
    async Task RetryStatisticsSession()
    {
        if(!statisticsWanted || statisticsClosed || hostingLobbyBusy || hostingOpenCode.Length==0 || hostingActor==null
            || statisticsCollection?.Activity.Phase!="faulted" || DateTime.UtcNow<statisticsRestartAfter) return;
        statisticsRestartAfter=DateTime.UtcNow.AddMinutes(1);
        string actor=hostingActor;
        var session=Session(LibraryRoot).Load();
        if((string?)session?["user"]?["id"]!=actor || (string?)session?["token"] is not string token) return;
        var old=statisticsCollection;statisticsCollection=null;statisticsGeneration++;statisticsViewGeneration++;
        if(old!=null)try{await old.DisposeAsync();}catch{ }
        if(statisticsWanted && !statisticsClosed && actor==hostingActor && hostingOpenCode.Length>0 && (string?)Session(LibraryRoot).Load()?["token"]==token)
            try{StartStatistics(actor,token);}catch{statisticsWanted=false;}
    }
    async Task RefreshStatisticsView()
    {
        if(statisticsStatusBusy || statisticsClosed)return;
        statisticsStatusBusy=true;
        int generation=statisticsViewGeneration;
        string? actor=hostingActor;
        var collection=statisticsCollection;
        try
        {
            var queue=await Task.Run(()=>StatisticsHealth.ReadQueue(dataRoot,actor));
            if(statisticsClosed || generation!=statisticsViewGeneration || actor!=hostingActor || collection!=statisticsCollection)return;
            var activity=collection?.Activity ?? new StatisticsActivity("inactive",hostingOpenCode.Length>0?"Stats collection is off for this lobby.":"Collection is not running. Open a lobby with Collect stats enabled to start.");
            StatisticsStatus.Text=activity.Phase=="faulted" && statisticsWanted?"Collection interrupted; retrying automatically.":activity.Message;
            StatisticsStatus.Foreground=new SolidColorBrush(activity.Phase=="faulted"?Color.FromRgb(255,201,154):activity.Phase=="collecting"?Color.FromRgb(123,228,189):Color.FromRgb(243,190,79));
            if (hostingOpenCode.Length > 0 && statisticsSetupPending)
                StatisticsStatus.Text="Close Splitgate to finish automatic stats setup.";
            else if (hostingOpenCode.Length > 0 && statisticsSetupError)
                StatisticsStatus.Text="Stats setup needs attention in Settings.";
            if(queue.LastMatch is { } last)
            {
                rotationLastMatch=last;
                StatisticsLastMatch.Text=$"{StatisticsHealth.Mode(last.Mode)} · {StatisticsHealth.Map(last.Map)} · {last.RecordedAt.ToLocalTime():g}";
                StatisticsLastMatchDetail.Text=StatisticsHealth.LastMatchDelivery(last);
            }
            else { StatisticsLastMatch.Text="No local matches for this account yet."; StatisticsLastMatchDetail.Text=""; }

        }
        catch { if(!statisticsClosed && actor==hostingActor) StatisticsLastMatchDetail.Text="Last match status is temporarily unavailable."; }
        finally {statisticsStatusBusy=false;}
    }
}
