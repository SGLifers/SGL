using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;
using SGL.Core;
using SGL.Desktop;

static partial class HostingDesktopChecks
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    static object? Call(object target, string method, params object?[] args) => target.GetType().GetMethod(method, Flags | BindingFlags.Public)!.Invoke(target, args);
    static void Set(MainWindow w, string name, object? value) => typeof(MainWindow).GetField(name, Flags)!.SetValue(w, value);
    static T Get<T>(MainWindow w, string name) { var field=typeof(MainWindow).GetField(name,Flags);return (T)(field!=null?field.GetValue(w):typeof(MainWindow).GetProperty(name,Flags)!.GetValue(w))!; }
    static T Control<T>(MainWindow w, string name) => (T)w.FindName(name);
    static void Check(bool result, string message) { if (!result) throw new Exception(message); }
    [STAThread]
    static void Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var resources = XDocument.Load("src/SGL.Desktop/App.xaml").Root!.Elements().Single();
        app.Resources = (ResourceDictionary)System.Windows.Markup.XamlReader.Parse(new XElement(XName.Get("ResourceDictionary", "http://schemas.microsoft.com/winfx/2006/xaml/presentation"), new XAttribute(XNamespace.Xmlns + "x", "http://schemas.microsoft.com/winfx/2006/xaml"), new XAttribute(XNamespace.Xmlns + "local", "clr-namespace:SGL.Desktop;assembly=SGL"), resources.Elements()).ToString());
        var task = Run(); var frame = new DispatcherFrame(); task.ContinueWith(_ => app.Dispatcher.BeginInvoke(() => frame.Continue = false)); Dispatcher.PushFrame(frame); task.GetAwaiter().GetResult(); app.Shutdown();
        Console.WriteLine("Passed Hosting desktop checks: spinner/announcements, native controls, bot balance/persistence, exact player selection, serialized actions, stats shutdown ordering, stale acknowledgements, policy edits and narrow layout. No real game or Discord writes.");
    }
    static async Task CheckJoinBalance(MainWindow w)
    {
        Check(w.FindName("HostBalanceJoins")==null,"Balancing joins should always be automatic");
        var game=new StatisticsGameSession(123,DateTimeOffset.UtcNow,"fixture",StatisticsScoreboard.VerifiedGameBuild);
        var state=new HostControlState("match","fixture-instance","fixture-match","ABC123",1,0,
            [new("host","Host",0,false,true,false),new HostPlayer("old","Old",1,false,false,false){ConnectionId="IpConnection_9"}],
            [new(0,"Alpha",false),new(1,"Bravo",false)],["team"],"")
            {JoinBalanceSupported=true,RuntimeSession="runtime",IsFreeForAll=false,Experience="Experience.Name.Primary"};
        var moves=new List<(string,string,string,string)>();
        Set(w,"hostControlGame",game);
        Set(w,"hostControlTransport",(Func<StatisticsGameSession,HostControlState,string,string,string,string,CancellationToken,Task<HostControlResult>>)
            ((g,s,a,t,v,r,c)=>{moves.Add((a,t,v,r));return Task.FromResult(new HostControlResult("requested","Requested"));}));
        async Task Observe(HostControlState snapshot)
        {
            Call(w,"ApplyHostControls",snapshot);
            await (Task<bool>)Call(w,"BalanceHostingJoin")!;
        }
        await Observe(state);
        state=state with {Players=[state.Players[0],state.Players[1] with {TeamId=0}]};
        await Observe(state);
        Check(moves.Count==0,"Manual move was automatically reversed");
        Set(w,"hostingMemoryRefreshRequested",false);
        state=state with {Players=[..state.Players,new HostPlayer("new","New",0,false,false,false){ConnectionId="IpConnection_42"}]};
        await Observe(state);
        await Observe(state);
        Check(moves.Count==1 && moves[0]==("team","new","1","SGL-JOIN:0:IpConnection_42:H"),"Expected one guarded move for the new connection");
        Check(!Get<bool>(w,"hostingMemoryRefreshRequested") && Get<bool>(w,"hostingRosterRefreshRequested"),"Join balance requested a full scan");
        await Observe(state with {Players=[..state.Players,new HostPlayer("late","Late",0,false,false,false){ConnectionId="IpConnection_88"}]});
        Check(moves.Count==2 && moves[1].Item2=="late","The next join was not balanced automatically");
        Set(w,"hostingRosterRefreshRequested",false);
        Set(w,"hostControlTransport",null);
    }
    static async Task CheckHostRotation(MainWindow w)
    {
        Control<CheckBox>(w,"HostingAutoRotate").IsChecked=false;
        var time=DateTimeOffset.UtcNow;
        var game=new StatisticsGameSession(123,time,"fixture",StatisticsScoreboard.VerifiedGameBuild);
        HostControlState State(string phase,string match="first",bool ended=false)=>new(phase,"fixture-instance",phase=="match"?match:"","ABC123",1,0,[],[],["select","start","end","return"],"")
            {RuntimeSession="fixture-runtime",RotationSupported=true,Experience=ended?"Experience.Name.PostGame":"Experience.Name.Primary"};
        var sent=new List<string>();var selectors=new List<string>();string selection=new('a',32);
        Set(w,"hostControlClock",(Func<DateTimeOffset>)(()=>time));Set(w,"hostControlGame",game);
        Set(w,"hostControlTransport",(Func<StatisticsGameSession,HostControlState,string,string,string,string,CancellationToken,Task<HostControlResult>>)
            ((g,s,a,t,v,r,c)=>{sent.Add(a);if(a=="select")selectors.Add(t);return Task.FromResult(new HostControlResult("requested","Requested"){RequestId=selection});}));
        Control<CheckBox>(w,"HostingCollectStats").IsChecked=false;
        Call(w,"ApplyHostControls",State("lobby"));
        Set(w,"hostingResult",new HostingSpin("Custom A","Map A"));Call(w,"BeginHostingRotation",false);
        var manualRun=Get<HostingMatchRotation>(w,"hostingRotationRun");
        Control<CheckBox>(w,"HostingAutoRotate").IsChecked=true;
        Check(ReferenceEquals(manualRun,Get<HostingMatchRotation>(w,"hostingRotationRun")),"Arming automatic rotation cancelled the pending manual transition");
        Check(!Control<Button>(w,"HostingNextMatchButton").IsEnabled && !Control<Button>(w,"HostingSpinButton").IsEnabled,"Concurrent next/spin clicks were allowed");
        await (Task)Call(w,"TickHostingRotation")!;time=time.AddSeconds(2);await (Task)Call(w,"TickHostingRotation")!;
        Check(sent.SequenceEqual(new[]{"select"}),"Lobby rotation did not select once before starting");
        Call(w,"ApplyHostControls",State("lobby") with {Selection=new(new('b',32),"verified","")});
        await (Task)Call(w,"TickHostingRotation")!;Check(sent.Count==1,"Stale selection started the match");
        Call(w,"ApplyHostControls",State("lobby") with {Selection=new(selection,"verified","")});
        await (Task)Call(w,"TickHostingRotation")!;Check(sent.SequenceEqual(new[]{"select","start"}),"Verified lobby selection did not start exactly once");
        Call(w,"ApplyHostControls",State("match","next"));await (Task)Call(w,"TickHostingRotation")!;
        Check(typeof(MainWindow).GetField("hostingRotationRun",Flags)!.GetValue(w)==null,"Launched rotation stayed active");
        var startAfterRotation=Control<CheckBox>(w,"HostingStartAfterRotation");
        startAfterRotation.IsChecked=false;
        foreach(bool automatic in new[]{false,true})
        {
            sent.Clear();
            Control<CheckBox>(w,"HostingAutoRotate").IsChecked=automatic;
            Set(w,"hostingResult",new HostingSpin("Custom A","Map A"));
            if(automatic)
            {
                Call(w,"ApplyHostControls",State("match","pause"));await (Task)Call(w,"TickHostingRotation")!;
                Call(w,"ApplyHostControls",State("match","pause",true));await (Task)Call(w,"TickHostingRotation")!;
                time=time.AddSeconds(9);await (Task)Call(w,"TickHostingRotation")!;
            }
            Call(w,"ApplyHostControls",State("lobby"));
            if(!automatic)Call(w,"HostingNextMatch",w,new RoutedEventArgs());
            await (Task)Call(w,"TickHostingRotation")!;
            time=time.AddSeconds(2);await (Task)Call(w,"TickHostingRotation")!;
            Check(!startAfterRotation.IsEnabled && !Control<Button>(w,"HostStartMatchButton").IsEnabled,"Start controls allowed changes during selection");
            Call(w,"ApplyHostControls",State("lobby") with {Selection=new(selection,"verified","")});
            await (Task)Call(w,"TickHostingRotation")!;
            time=time.AddMinutes(2);await (Task)Call(w,"TickHostingRotation")!;
            Check(sent.SequenceEqual(automatic?new[]{"return","select"}:new[]{"select"}) && selectors.Last()=="Custom A","Rotation did not wait in the lobby after applying the preview");
            Check(startAfterRotation.IsEnabled && Control<Button>(w,"HostStartMatchButton").IsEnabled && Control<CheckBox>(w,"HostingAutoRotate").IsChecked==automatic,"Manual start unavailable or rotation choice lost");
            Check(typeof(MainWindow).GetField("hostingResult",Flags)!.GetValue(w)==null,"Applied preview was not consumed");
            Call(w,"HostStartMatch",w,new RoutedEventArgs());
            Check(sent.Last()=="start" && sent.Count(a=>a=="start")==1,"Explicit start did not launch the prepared match once");
        }
        startAfterRotation.IsChecked=true;
        // A displayed faction is frozen for the transition, not rerolled or
        // resolved back to the family's default Aeros alias.
        Control<CheckBox>(w,"HostingAutoRotate").IsChecked=false;
        Call(w,"ApplyHostControls",State("lobby"));
        var faction=BaseModes.Find("team-swat-meridian");
        Set(w,"hostingResult",new HostingSpin("SWAT","Map A"){Submode=faction});
        Call(w,"BeginHostingRotation",false);await (Task)Call(w,"TickHostingRotation")!;
        time=time.AddSeconds(2);await (Task)Call(w,"TickHostingRotation")!;
        Check(selectors.Last()==faction.Variant,"Manual next lost the selected faction's exact native variant");
        Check(Get<HostingMatchRotation>(w,"hostingRotationRun").Choice.SelectionName==faction.Name,"Faction display name was lost during rotation");
        Call(w,"HostingCancelRotation",w,new RoutedEventArgs());
        // Observe a live match, then naturally completed postgame; require its local scoreboard.
        sent.Clear();Control<CheckBox>(w,"HostingAutoRotate").IsChecked=true;
        Call(w,"ApplyHostControls",State("match","automatic"));await (Task)Call(w,"TickHostingRotation")!;
        Control<CheckBox>(w,"HostingCollectStats").IsChecked=true;Set(w,"hostingOpenCode","ABC123");
        await (Task)Call(w,"SpinHosting")!;
        var queued = Get<HostingSpin>(w,"hostingResult");
        time=time.AddSeconds(60);Call(w,"ApplyHostControls",State("match","automatic",true));await (Task)Call(w,"TickHostingRotation")!;
        time=time.AddSeconds(10);await (Task)Call(w,"TickHostingRotation")!;
        Check(ReferenceEquals(queued,Get<HostingMatchRotation>(w,"hostingRotationRun").Choice),"Automatic rotation ignored the preview");
        Check(sent.Count==0 && Control<TextBlock>(w,"HostingRotationStatus").Text.Contains("scoreboard"),"Automatic rotation discarded a pending scoreboard");
        // Cancelling blocks all subsequent native actions, even with a valid later snapshot.
        Call(w,"HostingCancelRotation",w,new RoutedEventArgs());
        Control<CheckBox>(w,"HostingCollectStats").IsChecked=false;await (Task)Call(w,"TickHostingRotation")!;
        Check(sent.Count==0 && Control<CheckBox>(w,"HostingAutoRotate").IsChecked==false,"Cancelled automatic rotation still ran");
        Set(w,"hostingOpenCode","");Set(w,"hostControlTransport",null);Set(w,"hostControlClock",(Func<DateTimeOffset>)(()=>DateTimeOffset.UtcNow));
    }
    static async Task CheckHostControls(MainWindow w)
    {
        var game=new StatisticsGameSession(123,DateTimeOffset.UtcNow,"fixture",StatisticsScoreboard.VerifiedGameBuild);
        var state=new HostControlState("match","fixture-instance","fixture-match","ABC123",1,2,
            [new("alice","Alice",0,false,false,false),new("host","Host",1,false,true,false),new("bot","Bot",1,true,false,false)],
            [new(0,"Alpha",false),new(1,"Bravo",false),new(255,"Spectators",true)],
            ["restart","end","bots","team","kick"],""){BotFillSupported=true,BotTeamBalanceSupported=true,BotLobbySupported=true,LobbyCapacity=8,BotSettingsSupported=true};
        HostPlayer Player(object row)=>(HostPlayer)row.GetType().GetProperty("Player")!.GetValue(row)!;
        DataGrid Roster(string id)=>Get<List<DataGrid>>(w,"hostRosterTables").Single(g=>g.Items.Cast<object>().Any(row=>Player(row).Id==id));
        void Select(string id){var grid=Roster(id);grid.SelectedItem=grid.Items.Cast<object>().Single(row=>Player(row).Id==id);}
        var team=Control<ComboBox>(w,"HostPlayerTeam");
        Set(w,"hostControlGame",game);Call(w,"ApplyHostControls",state);
        Check(Get<List<DataGrid>>(w,"hostRosterTables").Count==3 && team.Items.Count==2,"Native roster/teams are missing, or match spectators were offered");
        Check(Control<Button>(w,"HostEndMatchButton").IsEnabled && !Control<Button>(w,"HostStartMatchButton").IsEnabled,"Game actions ignored their native phase");
        Select("alice");
        Check(Control<Button>(w,"HostKickPlayerButton").IsEnabled && !Control<Button>(w,"HostBanPlayerButton").IsEnabled,"Unresolved identity was allowed to create a ban");
        team.SelectedValue=1;
        Call(w,"ApplyHostControls",state with {Players=state.Players.Reverse().ToArray()});
        Check(Player(Get<object>(w,"hostSelectedPlayer")).Id=="alice" && (int)team.SelectedValue==1,"Roster refresh retargeted the selected player or destination");
        Call(w,"ApplyHostControls",state with {Players=state.Players.Where(p=>p.Id!="alice").ToArray()});
        Check(Get<object?>(w,"hostSelectedPlayer")==null && !Control<Button>(w,"HostKickPlayerButton").IsEnabled,"Departed player selection retargeted another player");
        Call(w,"ApplyHostControls",state);Select("host");
        Check(!Control<Button>(w,"HostKickPlayerButton").IsEnabled,"Local host could be kicked");
        Select("bot");Check(!Control<Button>(w,"HostKickPlayerButton").IsEnabled,"Bot was offered a human kick");
        Check(w.FindName("HostBotTarget")==null && w.FindName("HostBotAutoBalance")==null,"Obsolete bot settings were still visible");
        Call(w,"ApplyHostControls",state with {BotCount=0,BotCanInitialize=true});
        Check(Control<CheckBox>(w,"HostBotsEnabled").IsEnabled,"Initially disabled bots cannot be enabled");
        Call(w,"ApplyHostControls",state);
        string? sentTarget=null;int sends=0;
        var response=new TaskCompletionSource<HostControlResult>();
        Set(w,"hostControlTransport",(Func<StatisticsGameSession,HostControlState,string,string,string,string,CancellationToken,Task<HostControlResult>>)
            ((g,s,a,t,v,r,c)=>{sends++;sentTarget=t;return response.Task;}));
        var pending=(Task)Call(w,"RunHostControl","kick","alice","","")!;
        Check(sentTarget=="alice" && !Control<Button>(w,"HostEndMatchButton").IsEnabled,"Action did not bind to its exact target or lock concurrent controls");
        await (Task)Call(w,"RunHostControl","kick","bot","","")!;
        Check(sends==1,"Concurrent game requests were not serialized");
        Call(w,"ApplyHostControls",state with {State="next-match"});
        response.SetResult(new("requested","Old action response"));await pending;
        Check(Control<TextBlock>(w,"HostControlStatus").Text!="Old action response","Old acknowledgement replaced a new match's status");
        Call(w,"ApplyHostControls",state);
        var now=DateTimeOffset.UtcNow;
        Set(w,"hostControlClock",(Func<DateTimeOffset>)(()=>now));
        int kickRequests=0;
        Set(w,"hostControlTransport",(Func<StatisticsGameSession,HostControlState,string,string,string,string,CancellationToken,Task<HostControlResult>>)
            ((g,s,a,t,v,r,c)=>{kickRequests++;return Task.FromResult(new HostControlResult("requested","Checking the roster"));}));
        async Task KickAlice()=>await (Task)Call(w,"RunHostControl","kick","alice","","")!;
        var status=Control<TextBlock>(w,"HostControlStatus");
        await KickAlice();Select("alice");
        Check(!Control<Button>(w,"HostKickPlayerButton").IsEnabled,"Kick enabled before removal verification");
        await KickAlice();Check(kickRequests==1,"Pending removal sent a second kick");
        Call(w,"ApplyHostControls",state);
        Check(status.Text.Contains("Checking the roster"),"Connected player was reported removed");
        now=now.AddSeconds(9);Call(w,"ApplyHostControls",state);
        Check(status.Text.Contains("still in the roster") && kickRequests==1,"Unconfirmed removal was retried or reported successful");
        await KickAlice();Call(w,"ApplyHostControls",state with {Players=state.Players.Where(p=>p.Id!="alice").ToArray()});
        Check(status.Text=="Alice is no longer in the roster.","Actual removal was not confirmed");
        Call(w,"ApplyHostControls",state);await KickAlice();
        Call(w,"ApplyHostControls",state with {State="another-match",Players=[]});
        Check(status.Text.Contains("could not be confirmed"),"A match change falsely confirmed a kick");
        Call(w,"ApplyHostControls",state);await KickAlice();Call(w,"ApplyHostControls",state with {Players=[]});
        Check(status.Text.Contains("Checking the roster"),"An empty roster falsely confirmed a kick");
        now=now.AddSeconds(9);Call(w,"ApplyHostControls",state with {Players=[]});
        Check(status.Text.Contains("roster is unavailable"),"Unavailable roster did not expire as unconfirmed");
        Call(w,"ApplyHostControls",state);await KickAlice();Call(w,"ApplyHostControls",HostControlState.Unavailable());
        Check(status.Text.Contains("could not be confirmed"),"Unavailable host state falsely confirmed a kick");
        Call(w,"ApplyHostControls",state);
        Set(w,"hostControlClock",(Func<DateTimeOffset>)(()=>DateTimeOffset.UtcNow));
        var stopping=new TaskCompletionSource();Set(w,"statisticsStopping",stopping.Task);
        Set(w,"hostControlTransport",(Func<StatisticsGameSession,HostControlState,string,string,string,string,CancellationToken,Task<HostControlResult>>)
            ((g,s,a,t,v,r,c)=>{sends++;return Task.FromResult(new HostControlResult("requested","End requested"));}));
        pending=(Task)Call(w,"RunHostControl","end","","","")!;await Task.Delay(20);
        Check(sends==1,"End reached the game before pending stats shutdown completed");
        stopping.SetResult();await pending;Check(sends==2,"End request was not sent after stats shutdown");
        Set(w,"statisticsCollection",new StatisticsCollection(Path.GetTempPath(),"fixture-actor","fixture-token","","fixture.log",_=>{}));
        var preparing=new TaskCompletionSource();var armed=new TaskCompletionSource();
        Set(w,"hostControlStatsArm",(Func<string,string,CancellationToken,Task>)((actor,code,cancel)=>
        {
            Check(typeof(MainWindow).GetField("statisticsCollection",Flags)!.GetValue(w)==null,"New stats collection was prepared before the old session stopped");
            preparing.SetResult();return armed.Task;
        }));
        pending=(Task)Call(w,"RunHostControl","restart","","","")!;
        await preparing.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Check(sends==2,"Fast restart reached the game before the next-match subscription was armed");
        armed.SetResult();await pending;Check(sends==3,"Armed restart was not sent");
        Set(w,"hostControlStatsArm",null);
        var accounts=Get<HostingAccountResolver>(w,"hostAccountResolver");
        string account=new('a',32);
        var returning=state.Players[0] with {Name="Player 266",ConnectionId="IpConnection_123"};
        var bannedState=state with {Players=[state.Players[1],returning]};
        var banHttp=Get<FakeHosting>(w,"hostingTransport");
        banHttp.BanResponse=System.Text.Json.JsonSerializer.Serialize(new {revision=1,bans=new[]{
            new {fingerprint=GlobalBanList.Fingerprint("eos:"+account),name="Alice",reason="fixture",createdAt=1700000000}
        }});
        await (Task)Call(w,"SyncGlobalBans",(object?)null)!;
        Check(Get<HostBan[]>(w,"hostBans").Length==1 && Control<ListBox>(w,"HostBanList").Items.Count==1,"Shared ban did not reach Hosting");
        int bansSent=0;
        Set(w,"hostControlTransport",(Func<StatisticsGameSession,HostControlState,string,string,string,string,CancellationToken,Task<HostControlResult>>)
            ((g,s,a,t,v,r,c)=>{Check(a=="kick" && t==returning.Id,"Ban enforcement retargeted a different action/player");bansSent++;return Task.FromResult(new HostControlResult("requested","Requested"));}));
        Call(w,"ApplyHostControls",bannedState);await (Task)Call(w,"EnforceHostBans")!;
        Check(bansSent==0,"Unresolved returning player was kicked based on a placeholder/name guess");
        string Connection(string id)=>"[2026.12.11-06.00.13:831][576]LogNet: AddClientConnection: Added client connection: [UNetConnection] RemoteAddr: EOS:"+account+":GameNetDriver:26, Name: "+id+", Driver: Name:GameNetDriver Def:GameNetDriver NetDriverEOSBase_1, IsServer: YES, PC: NULL, Owner: NULL, UniqueId: INVALID";
        accounts.Observe(Connection(returning.ConnectionId));
        accounts.Observe("[2026.12.11-06.00.13:831][576]LogNet: Login request: ?Name=Alice?InputMethod=MouseAndKeyboard userId: Epic:23 (EAS=[] EOS=["+account+"]) platform: None");
        Call(w,"ApplyHostControls",bannedState);
        Check((string?)Roster(returning.Id).Items.Cast<object>().Single(row=>Player(row).Id==returning.Id).GetType().GetProperty("Name")!.GetValue(Roster(returning.Id).Items.Cast<object>().Single(row=>Player(row).Id==returning.Id))=="Alice","Exact account name was not displayed for Player N");
        await (Task)Call(w,"EnforceHostBans")!;await (Task)Call(w,"EnforceHostBans")!;
        Check(bansSent==1,"Ban was not enforced or was retried while verification was pending");
        returning=returning with {ConnectionId="IpConnection_124"};accounts.Observe(Connection(returning.ConnectionId));
        bannedState=bannedState with {Players=[state.Players[1],returning]};
        Call(w,"ApplyHostControls",bannedState);await (Task)Call(w,"EnforceHostBans")!;
        Check(bansSent==2,"A new connection with the same player-state ID bypassed the persisted ban");
        Call(w,"ApplyHostControls",bannedState with {Players=[state.Players[1]]});
        returning=returning with {ConnectionId="IpConnection_125"};accounts.Observe(Connection(returning.ConnectionId).Replace(account,new string('b',32)));
        Call(w,"ApplyHostControls",state with {Players=[state.Players[1],returning]});await (Task)Call(w,"EnforceHostBans")!;
        Check(bansSent==2,"A different account reusing the state object/name was removed");
        banHttp.BanResponse="""{"revision":2,"bans":[]}""";
        await (Task)Call(w,"SyncGlobalBans",(object?)null)!;
        Check(Get<HostBan[]>(w,"hostBans").Length==0 && Control<ListBox>(w,"HostBanList").Items.Count==0,"Remote unban did not remove the cached entry");
        returning=returning with {ConnectionId="IpConnection_126"};accounts.Observe(Connection(returning.ConnectionId));
        Call(w,"ApplyHostControls",state with {Players=[state.Players[1],returning]});await (Task)Call(w,"EnforceHostBans")!;
        Check(bansSent==2,"An unbanned player was removed");
        Set(w,"hostControlTransport",null);
        var lobby=state with {Phase="lobby",State="",Actions=["start","visibility","team","kick"]};
        Call(w,"ApplyHostControls",lobby);
        Check(team.Items.Count==2 && Control<Button>(w,"HostStartMatchButton").IsEnabled && !Control<Button>(w,"HostEndMatchButton").IsEnabled,"Lobby-only team/visibility/start capabilities were lost");
        var visibility=Control<ComboBox>(w,"HostVisibility");visibility.SelectedValue="2";Call(w,"ApplyHostControls",lobby);
        Check((string)visibility.SelectedValue=="2","Polling discarded an unapplied visibility choice");
        Call(w,"ApplyHostControls",lobby with {Code="NEW123"});
        Check((string)visibility.SelectedValue=="1","An old lobby's unapplied policy crossed into another lobby");
        Call(w,"ApplyHostControls",state);Select("alice");
    }
    static void CheckEventReadPolicy(MainWindow w)
    {
        var state=new HostControlState("match","instance","state","ABC123",1,0,[],[],[],""){Experience="Experience.Name.Primary"};
        Set(w,"hostControlState",state);Set(w,"hostingMemoryRefreshRequested",false);Set(w,"hostingEventSettleUntil",DateTime.MinValue);
        Set(w,"hostingRotationRun",null);Set(w,"hostKickPending",null);
        Check(!(bool)Call(w,"HostingNeedsMemoryRead")!,"An unchanged active match still requested periodic full memory reads");
        Call(w,"RequestHostingMemoryRefresh");
        Check((bool)Call(w,"HostingNeedsMemoryRead")!,"An event or explicit host action did not request a snapshot");
        Set(w,"hostingMemoryRefreshRequested",false);
        Check((bool)Call(w,"HostingNeedsMemoryRead")!,"Transition settling reads were suppressed too early");
        Set(w,"hostingEventSettleUntil",DateTime.MinValue);
        foreach(string phase in new[]{"Experience.Name.PreGame","Experience.Name.PostGame"})
        {Set(w,"hostControlState",state with {Experience=phase});Check((bool)Call(w,"HostingNeedsMemoryRead")!,"Pregame/postgame polling was suppressed");}
        Set(w,"hostControlState",state);Set(w,"hostingMemoryRefreshRequested",true);
    }
    static void CheckTeamTables(MainWindow w)
    {
        var state=new HostControlState("match","roster-instance","roster-state","ABC123",1,0,
            [new("a","Alice",0,false,false,false){CanSpectate=true},new("b","Bob",1,false,false,false),new("s","Watching",254,false,false,true){CanPlay=true}],
            [new(0,"Red",false),new(1,"Blue",false),new(2,"Green",false),new(254,"Spectators",true)],["team","spectate"],""){IsFreeForAll=false};
        Call(w,"ApplyHostControls",state);
        var tables=Get<List<DataGrid>>(w,"hostRosterTables");
        Check(tables.Count==4 && tables[2].Items.Count==0 && tables[^1].Items.Count==1,"Team tables lost empty teams or spectators");
        tables[0].SelectedIndex=0;
        Check(Control<Button>(w,"HostSpectatePlayerButton").IsEnabled,"A supported player was not offered Move to Spectators");
        tables[1].SelectedIndex=0;
        Check(tables[0].SelectedItem==null,"Multiple team tables retained different selected players");
        Call(w,"ApplyHostControls",state with {Players=[state.Players[0],state.Players[1] with {TeamId=2},state.Players[2]]});
        Check(Get<List<DataGrid>>(w,"hostRosterTables")[2].SelectedItem!=null && Control<TextBlock>(w,"HostPlayerSelection").Text.Contains("Bob"),"Selection did not follow the same player to another team");
        Call(w,"ApplyHostControls",state with {IsFreeForAll=true});
        tables=Get<List<DataGrid>>(w,"hostRosterTables");
        Check(tables.Count==2 && tables[0].Items.Count==2 && tables[1].Items.Count==1,"FFA did not collapse active players into one Game table");
        Call(w,"ApplyHostControls",state with {Teams=Enumerable.Range(0,24).Select(i=>new HostTeam(i,"Squad "+i,false)).Append(new(254,"Spectators",true)).ToArray()});
        Check(Get<List<DataGrid>>(w,"hostRosterTables").Count==25,"Arena Royale squad tables were collapsed");
        Call(w,"ApplyHostControls",state);
    }
    static async Task CheckHostingBotSettings(MainWindow w)
    {
        var game=new StatisticsGameSession(123,DateTimeOffset.UtcNow,"fixture",StatisticsScoreboard.VerifiedGameBuild);
        HostControlState State(string name)=>new("match","bot-instance",name,"ABC123",1,0,[new("host","Host",0,false,true,false)],[],["bots"],"")
            {RuntimeSession="bot-runtime",BotCanInitialize=true,BotSettingsSupported=true,BotFillSupported=true,BotTeamBalanceSupported=true,BotLobbySupported=true,LobbyCapacity=8,BotAutoRebalance=false,Experience="Experience.Name.Primary"};
        var sent=new List<(string Count,string Balance)>();
        Set(w,"hostControlGame",game);
        Set(w,"hostControlTransport",(Func<StatisticsGameSession,HostControlState,string,string,string,string,CancellationToken,Task<HostControlResult>>)
            ((g,s,a,t,v,r,c)=>{Check(a=="bots","Bot policy sent an unrelated action");sent.Add((v,r));return Task.FromResult(new HostControlResult("verified","Applied"));}));
        Set(w,"rememberedHostingBots",null);
        Call(w,"ApplyHostControls",State("first"));await (Task)Call(w,"ApplyRememberedHostingBots")!;
        Check(sent.Count==0,"A gamemode's own bot settings were overridden without a saved choice");
        await (Task)Call(w,"ApplyHostingBots",new HostingBotSettings(true),true)!;
        Check(sent.SequenceEqual(new[]{("1","fill:lobby")}),"Bot toggle did not use the native lobby size");
        Set(w,"rememberedHostingBots",null);Call(w,"InitializeHostingBotSettings");
        Check(Get<HostingBotSettings>(w,"rememberedHostingBots")==new HostingBotSettings(true),"Bot settings were not persisted/reloaded");
        Check(Control<CheckBox>(w,"HostBotsEnabled").IsChecked==true,"Saved bot setting was not restored");
        await (Task)Call(w,"ApplyRememberedHostingBots")!;Check(sent.Count==1,"Manual bot choice was immediately applied a second time");
        Call(w,"ApplyHostControls",State("second") with {Experience="Experience.Name.PreGame"});await (Task)Call(w,"ApplyRememberedHostingBots")!;
        Check(sent.Count==1,"Saved bot settings were consumed by the temporary pregame spawner");
        Call(w,"ApplyHostControls",State("second"));await (Task)Call(w,"ApplyRememberedHostingBots")!;
        Call(w,"ApplyHostControls",HostControlState.Unavailable());await (Task)Call(w,"ApplyRememberedHostingBots")!;
        Call(w,"ApplyHostControls",State("lobby") with {Phase="lobby",State="",Actions=[]});await (Task)Call(w,"ApplyRememberedHostingBots")!;
        Call(w,"ApplyHostControls",State("second"));await (Task)Call(w,"ApplyRememberedHostingBots")!;
        Check(sent.Count==2,"Next match did not restore once, or a transient read caused a repeat");
        Call(w,"ApplyHostControls",State("third") with {Experience="Experience.Name.PostGame"});await (Task)Call(w,"ApplyRememberedHostingBots")!;
        Check(sent.Count==2,"Bot policy spawned bots in a completed match");
        Call(w,"ApplyHostControls",State("lobby") with {Phase="lobby",State="",Actions=["start","select"]});await (Task)Call(w,"ApplyRememberedHostingBots")!;
        Call(w,"ApplyHostControls",State("second"));await (Task)Call(w,"ApplyRememberedHostingBots")!;
        Check(sent.Count==3,"Reused match object names prevented restoring bot settings after a lobby return");
        await (Task)Call(w,"ApplyHostingBots",new HostingBotSettings(false),true)!;
        Call(w,"ApplyHostControls",State("fourth"));await (Task)Call(w,"ApplyRememberedHostingBots")!;
        Check(sent.Count==5 && sent[^1]==("0","fill:lobby"),"Disabling bots did not carry into the next match");
        Call(w,"ApplyHostControls",State("lobby") with {Phase="lobby",State="",Actions=["start","select"]});
        var toggle=Control<CheckBox>(w,"HostBotsEnabled");
        toggle.IsChecked=true;Call(w,"HostBotsChanged",toggle,new RoutedEventArgs());
        Check(sent.Count==5 && Get<HostingBotSettings>(w,"rememberedHostingBots").Enabled,"Lobby choice should be saved without touching the temporary spawner");
        Call(w,"ApplyHostControls",State("fifth"));await (Task)Call(w,"ApplyRememberedHostingBots")!;
        Check(sent.Count==6 && sent[^1]==("1","fill:lobby"),"Saved lobby choice was not applied");
        int roundRequests=sent.Count;
        var roundState=Get<HostControlState>(w,"hostControlState");
        Call(w,"ApplyHostControls",roundState with {Experience="Experience.Name.Intermission"});await (Task)Call(w,"ApplyRememberedHostingBots")!;
        Check(sent.Count==roundRequests,"Bots spawned during intermission");
        Call(w,"ApplyHostControls",roundState);await (Task)Call(w,"ApplyRememberedHostingBots")!;
        Check(sent.Count==roundRequests+1,"A new round reused the previous round's bot application");
        Set(w,"rememberedHostingBots",null);
        Call(w,"SaveHostingBotSettings",new HostingBotSettings(true));
        Set(w,"hostControlTransport",(Func<StatisticsGameSession,HostControlState,string,string,string,string,CancellationToken,Task<HostControlResult>>)
            ((g,s,a,t,v,r,c)=>{sent.Add((v,r));return Task.FromResult(new HostControlResult("unconfirmed","Unknown outcome"));}));
        int uncertainBefore=sent.Count;
        Call(w,"ApplyHostControls",State("sixth"));await (Task)Call(w,"ApplyRememberedHostingBots")!;
        await (Task)Call(w,"ApplyRememberedHostingBots")!;Check(sent.Count==uncertainBefore+1,"An uncertain automatic bot change was retried");
        Set(w,"rememberedHostingBots",null);
        var pending=new TaskCompletionSource<HostControlResult>();
        Set(w,"hostControlTransport",(Func<StatisticsGameSession,HostControlState,string,string,string,string,CancellationToken,Task<HostControlResult>>)
            ((g,s,a,t,v,r,c)=>pending.Task));
        var stale=(Task)Call(w,"ApplyHostingBots",new HostingBotSettings(true),true)!;
        Call(w,"ApplyHostControls",State("seventh"));pending.SetResult(new("verified","Old result"));await stale;
        Check(Get<HostingBotSettings?>(w,"rememberedHostingBots")==null,"A stale match response persisted bot settings");
        int warmupSends=0;
        Set(w,"hostControlTransport",(Func<StatisticsGameSession,HostControlState,string,string,string,string,CancellationToken,Task<HostControlResult>>)
            ((g,s,a,t,v,r,c)=>{warmupSends++;return Task.FromResult(new HostControlResult("verified","Applied"));}));
        Call(w,"ApplyHostControls",State("warmup") with {Experience="Experience.Name.PreGame"});
        await (Task)Call(w,"ApplyHostingBots",new HostingBotSettings(true),true)!;
        Call(w,"ApplyHostControls",State("warmup"));await (Task)Call(w,"ApplyRememberedHostingBots")!;
        Check(warmupSends==2,"Applying bots manually during pregame prevented restoration to the gameplay spawner");
        Set(w,"rememberedHostingBots",null);
        sent.Clear();
        Set(w,"hostControlTransport",(Func<StatisticsGameSession,HostControlState,string,string,string,string,CancellationToken,Task<HostControlResult>>)
            ((g,s,a,t,v,r,c)=>{sent.Add((v,r));return Task.FromResult(new HostControlResult("verified","Filled"));}));
        var population=State("population");
        Call(w,"ApplyHostControls",population);await (Task)Call(w,"ApplyHostingBots",new HostingBotSettings(true),true)!;
        var joined=population with {Players=[..population.Players,new("guest","Guest",1,false,false,false)]};
        Call(w,"ApplyHostControls",joined);await (Task)Call(w,"ApplyRememberedHostingBots")!;
        Check(sent.Count==2 && sent.All(x=>x==("1","fill:lobby")),"Human join did not reconcile the saved total player target");
        Call(w,"ApplyHostControls",joined with {BotCount=6,Players=[..joined.Players,..Enumerable.Range(0,6).Select(i=>new HostPlayer("bot"+i,"Bot",i%2,true,false,false)),new("spec","Spectator",255,false,false,true)]});
        await (Task)Call(w,"ApplyRememberedHostingBots")!;
        Check(sent.Count==2,"Bot/spectator changes caused a population feedback loop");
        Call(w,"ApplyHostControls",population);await (Task)Call(w,"ApplyRememberedHostingBots")!;
        Check(sent.Count==3,"Human departure did not refill the target population");
        Call(w,"ApplyHostControls",population with {Players=[]});await (Task)Call(w,"ApplyRememberedHostingBots")!;
        Check(sent.Count==3,"An incomplete roster triggered a bot fill");
        Call(w,"ApplyHostControls",population with {LobbyCapacity=null});await (Task)Call(w,"ApplyRememberedHostingBots")!;
        Check(sent.Count==3,"Missing capacity fell back to a fixed count");
        Call(w,"ApplyHostControls",population with {LobbyCapacity=12});await (Task)Call(w,"ApplyRememberedHostingBots")!;
        await (Task)Call(w,"ApplyRememberedHostingBots")!;
        Check(sent.Count==4,"A lobby resize should reconcile only once");
        Call(w,"ApplyHostControls",State("old-collector") with {BotLobbySupported=false});
        await (Task)Call(w,"ApplyHostingBots",new HostingBotSettings(true),true)!;
        await (Task)Call(w,"ApplyRememberedHostingBots")!;
        Check(sent.Count==4 && !toggle.IsEnabled,"An older collector received a lobby switch as a bot count");
        Set(w,"rememberedHostingBots",null);
        var native=State("native") with {LobbyCapacity=2,BotCount=1};
        Call(w,"ApplyHostControls",native);await (Task)Call(w,"ApplyRememberedHostingBots")!;
        Check(toggle.IsChecked==true && sent.Count==5,"Native bots did not adopt automatic balancing");
        var full=native with {BotCount=0,Players=joined.Players,BotAutoRebalance=true};
        Call(w,"ApplyHostControls",full);await (Task)Call(w,"ApplyRememberedHostingBots")!;
        Check(toggle.IsChecked==true && sent.Count==5,"A full human lobby lost its enabled preference or retriggered filling");
        Call(w,"ApplyHostControls",full with {Players=population.Players});await (Task)Call(w,"ApplyRememberedHostingBots")!;
        Check(sent.Count==6 && sent[^1]==("1","fill:lobby"),"Bots did not refill a vacated seat");
        Set(w,"hostControlTransport",null);
    }
    static async Task CheckBotTeamCorrections(MainWindow w)
    {
        var now=DateTimeOffset.UtcNow;Set(w,"hostControlClock",(Func<DateTimeOffset>)(()=>now));
        var host=new HostPlayer("host","Host",0,false,true,false);var guest=new HostPlayer("guest","Guest",1,false,false,false);
        var bots=Enumerable.Range(0,6).Select(i=>new HostPlayer("bot"+i,"Bot "+i,i%2,true,false,false)).ToArray();
        var state=new HostControlState("match","instance","bot-team-state","ABC123",1,6,[host,guest,..bots],[new(0,"Alpha",false),new(1,"Bravo",false),new(254,"Spectators",true)],["bots"],"")
            {RuntimeSession="bot-team-runtime",Experience="Experience.Name.Primary",IsFreeForAll=false,BotSettingsSupported=true,BotFillSupported=true,BotTeamBalanceSupported=true,BotLobbySupported=true,LobbyCapacity=8};
        int sent=0;bool fail=false;
        Set(w,"hostControlTransport",(Func<StatisticsGameSession,HostControlState,string,string,string,string,CancellationToken,Task<HostControlResult>>)
            ((g,s,a,t,v,r,c)=>{sent++;Check(a=="bots" && v=="1" && r=="fill:lobby","Team correction changed target or used another host action");return Task.FromResult(new HostControlResult(fail?"unconfirmed":"verified","Fixture"));}));
        Call(w,"ApplyHostControls",state);await (Task)Call(w,"ApplyHostingBots",new HostingBotSettings(true),true)!;
        Call(w,"ApplyHostControls",state with {Players=[host,guest with {IsSpectator=true,TeamId=254},..bots]});await (Task)Call(w,"ApplyRememberedHostingBots")!;
        var returned=state with {Players=[host,guest with {TeamId=0},..bots]};
        Call(w,"ApplyHostControls",returned);await (Task)Call(w,"ApplyRememberedHostingBots")!;
        Check(sent==3,"Alpha to Spectators to Alpha did not reconcile each human-team change");
        Call(w,"ApplyHostControls",state);await (Task)Call(w,"ApplyRememberedHostingBots")!;
        Check(sent==4,"Changing human teams with an unchanged player count did not rebalance bots");
        var uneven=state with {Players=[host,guest with {TeamId=0},..bots.Select(b=>b with {TeamId=0})]};
        Call(w,"ApplyHostControls",uneven);await (Task)Call(w,"ApplyHostingBots",new HostingBotSettings(true),true)!;
        int first=sent;
        await (Task)Call(w,"ApplyRememberedHostingBots")!;Check(sent==first,"An unchanged snapshot repeated a bot correction");
        for(int i=0;i<3;i++)
        {
            Call(w,"ApplyHostControls",uneven with {Players=uneven.Players.Select(p=>p.Id=="bot0"?p with {Id="replacement"+i}:p).ToArray()});
            await (Task)Call(w,"ApplyRememberedHostingBots")!;
        }
        Check(sent==first+2,"Bot correction was not bounded to two follow-ups with new native evidence");
        fail=true;Call(w,"ApplyHostControls",uneven);await (Task)Call(w,"ApplyHostingBots",new HostingBotSettings(true),true)!;first=sent;
        Call(w,"ApplyHostControls",uneven with {Players=uneven.Players.Select(p=>p.Id=="bot0"?p with {Id="after-failure"}:p).ToArray()});
        await (Task)Call(w,"ApplyRememberedHostingBots")!;Check(sent==first,"An uncertain bot correction was automatically retried");
        fail=false;Call(w,"ApplyHostControls",uneven);await (Task)Call(w,"ApplyHostingBots",new HostingBotSettings(true),true)!;first=sent;now=now.AddSeconds(11);
        Call(w,"ApplyHostControls",uneven with {Players=uneven.Players.Select(p=>p.Id=="bot0"?p with {Id="after-deadline"}:p).ToArray()});
        await (Task)Call(w,"ApplyRememberedHostingBots")!;Check(sent==first,"Bot correction continued beyond its settling window");
        Call(w,"ApplyHostControls",uneven with {BotTeamBalanceSupported=false});
        await (Task)Call(w,"ApplyHostingBots",new HostingBotSettings(true),true)!;
        Check(sent==first && Control<TextBlock>(w,"HostBotPolicyStatus").Text.Contains("Restart Splitgate"),"An older bridge was treated as supporting verified bot team balancing");
        Set(w,"rememberedHostingBots",null);Set(w,"hostControlTransport",null);Set(w,"hostControlClock",(Func<DateTimeOffset>)(()=>DateTimeOffset.UtcNow));
    }
    static async Task CheckAutomaticKicks(MainWindow w)
    {
        Check(Control<CheckBox>(w,"HostAutoZeroEnabled").IsChecked==true,"Zero-kill rule not on by default");
        var now=DateTimeOffset.UtcNow;Set(w,"hostControlClock",(Func<DateTimeOffset>)(()=>now));
        Set(w,"hostControlGame",new StatisticsGameSession(123,now,"fixture",StatisticsScoreboard.VerifiedGameBuild));
        var host=new HostPlayer("host","Host",0,false,true,false);
        var remote=new HostPlayer("1","Alice",0,false,false,false){ConnectionId="IpConnection_1"};
        HostControlState S(string phase)=>new("match","instance","zero-test","ABC123",1,0,[host,remote],[],["kick"],"")
            {RuntimeSession="runtime",ModerationSupported=true,Experience="Experience.Name."+phase,FinalKills=phase=="PostGame"?new Dictionary<string,long>{{"host",0},{"1",0}}:null};
        int sent=0;
        Set(w,"hostControlTransport",(Func<StatisticsGameSession,HostControlState,string,string,string,string,CancellationToken,Task<HostControlResult>>)
            ((g,state,a,t,v,r,c)=>{Check(a=="kick"&&t=="1"&&v=="IpConnection_1"&&r=="SGL-AUTO-ZERO","Zero-kill kick lost verified player/connection");sent++;return Task.FromResult(new HostControlResult("requested","Removal requested"));}));
        Call(w,"ApplyHostControls",S("Primary"));await (Task)Call(w,"EnforceHostAutoKick")!;
        now=now.AddSeconds(120);await (Task)Call(w,"EnforceHostAutoKick")!;
        Check(sent==0,"Player was kicked during the match");
        Call(w,"ApplyHostControls",S("PostGame"));await (Task)Call(w,"EnforceHostAutoKick")!;
        Check(sent==0,"Unsettled results caused removal");now=now.AddSeconds(3);await (Task)Call(w,"EnforceHostAutoKick")!;
        Check(sent==1,"Eligible zero-kill player was not removed after the match");
        await (Task)Call(w,"EnforceHostAutoKick")!;Check(sent==1,"Pending removal was duplicated");
        Call(w,"ApplyHostControls",S("PostGame") with{Players=[host]});
        Control<CheckBox>(w,"HostAutoZeroEnabled").IsChecked=false;Call(w,"HostApplyAutoKickRules",w,new RoutedEventArgs());
        Call(w,"InitializeHostAutoKick");Check(Control<CheckBox>(w,"HostAutoZeroEnabled").IsChecked==false,"Disabled zero-kill rule was not saved");
        Set(w,"hostControlTransport",null);Set(w,"hostControlClock",(Func<DateTimeOffset>)(()=>DateTimeOffset.UtcNow));
    }
    static async Task Run()
    {
        string temp = Path.Combine(Path.GetTempPath(), "SGL-hosting-ui-" + Guid.NewGuid().ToString("N")), data = Path.Combine(temp, "Data"), cloud = Path.Combine(temp, "CloudSave");
        Directory.CreateDirectory(cloud); File.WriteAllText(Path.Combine(cloud, "CloudSaveManifest.json"), "{\"Files\":[]}");
        await CheckBatchPublishing(Path.Combine(temp, "Uploads"), cloud);
        await DiagnosticChecks.Run(Path.Combine(temp, "DiagnosticFixture"), Check);
        var w = new MainWindow(["--data", data, "--cloud-save", cloud, "--no-update", "--no-mod-refresh"]);
        Check(Control<CheckBox>(w,"HostingAutoRotate").IsChecked==true,"Automatic rotation is not on by default");
        Check(Control<CheckBox>(w,"HostingStartAfterRotation").IsChecked==true,"Start after rotation is not on by default");
        Check(Control<CheckBox>(w,"HostingShuffleTeams").IsChecked==true,"Team shuffling is not on by default");
        Control<CheckBox>(w,"HostingShuffleTeams").IsChecked=false;
        string scoreboardOutput=Path.Combine(data,"ScoreboardPoC");
        Check(Directory.Exists(scoreboardOutput),"Startup did not prepare a fresh scoreboard output folder");
        string existingScoreboardStatus=Path.Combine(scoreboardOutput,"status.json");
        File.WriteAllText(existingScoreboardStatus,"retained collector runtime status");
        Control<TextBox>(w,"StatisticsLogPath").Text=Path.Combine(temp,"no-live-game.log");
        Check(Control<Button>(w,"InstallScoreboardCollectorButton")!=null && Control<Button>(w,"OpenLocalMatchesButton")!=null,"Local scoreboard setup controls are missing");
        Check(Control<TextBlock>(w,"StatisticsStatus")!=null && Control<TextBlock>(w,"StatisticsLastMatch")!=null,"Current/last match status is missing");
        Check(w.FindName("StatisticsCollectorStatus")==null && w.FindName("StatisticsUploadStatus")==null && w.FindName("StatisticsAttention")==null,"Collection status still contains diagnostic noise");
        Check(Control<CheckBox>(w,"AutoUpdate").IsChecked==true,"Automatic updates must default on");
        Set(w,"modGameRunning",(Func<bool>)(()=>false));
        Check(Get<bool>(w,"CanApplyAutomaticUpdate"),"Idle app should accept a verified automatic update");
        Set(w,"hostingOpenCode","LIVE12");
        Check(!Get<bool>(w,"CanApplyAutomaticUpdate"),"Automatic update could interrupt an open lobby");
        Set(w,"hostingOpenCode","");Set(w,"modGameRunning",(Func<bool>)(()=>true));
        Check(!Get<bool>(w,"CanApplyAutomaticUpdate"),"Automatic update could interrupt a running game");
        Set(w,"modGameRunning",(Func<bool>)(()=>false));Set(w,"dirty",true);
        Check(!Get<bool>(w,"CanApplyAutomaticUpdate"),"Automatic update could discard editor changes");Set(w,"dirty",false);
        Set(w, "hostingEndpointOverride", "");
        Check(Control<TabControl>(w, "Tabs").Items.Count == 5 && ReferenceEquals(Control<TabControl>(w, "Tabs").Items[0], Control<TabItem>(w, "HostingTab")), "Hosting must be the first tab");
        Set(w, "changingContentView", true); Control<TabControl>(w, "ModeViews").SelectedIndex = 1; Set(w, "changingContentView", false); Control<TabItem>(w, "HostingTab").IsSelected = true;
        Check(!Get<bool>(w, "RemoteViewSelected"), "Hosting entered the mode community view");
        var presets = Control<ComboBox>(w, "HostingPreset"); Check(presets.Items.Count == 2, "Spinner defaults missing");
        presets.SelectedItem = "Quick Play";
        Control<TextBox>(w, "HostingPresetName").Text = "Friday event"; Call(w, "CopyHostingPreset", w, new RoutedEventArgs());
        Check((string)presets.SelectedItem == "Friday event" && presets.Items.Count == 3, "Rotation preset copy failed");
        Control<TextBox>(w, "HostingModesInput").Text = "Custom A\nCustom B"; Call(w, "SaveHostingModes", w, new RoutedEventArgs());
        Control<TextBox>(w, "HostingMapListName").Text = "Custom maps"; Control<TextBox>(w, "HostingMapsInput").Text = "Map A\nMap B"; Call(w, "SaveHostingMapList", w, new RoutedEventArgs());
        Control<ComboBox>(w, "HostingAssignedMode").SelectedItem = "Custom A"; Control<ListBox>(w, "HostingAssignedLists").SelectedItems.Add("Custom maps"); Call(w, "SaveHostingLinks", w, new RoutedEventArgs());
        string? previous = null;
        for (int i = 0; i < 10; i++)
        {
            Call(w, "HostingSpinClick", w, new RoutedEventArgs());
            var spin = Get<HostingSpin>(w, "hostingResult"); Check(spin.Gamemode == "Custom A" && spin.Map != previous && spin.Map is "Map A" or "Map B", "Spinner ignored links or immediate-map cooldown"); previous = spin.Map;
        }
        var saved = HostingRotation.Read(File.ReadAllText(Path.Combine(data, "Hosting", "rotations.json")));
        Check(saved["Friday event"].Gamemodes.SequenceEqual(new[] { "Custom A", "Custom B" }) && saved["Quick Play"].Gamemodes.Count == 10, "Spinner persistence mutated the source preset");
        Control<TextBox>(w, "HostingModesInput").Clear(); Call(w, "SaveHostingModes", w, new RoutedEventArgs());
        Check((string)presets.SelectedItem == "Friday event" && Control<TextBox>(w, "HostingModesInput").Text == "", "Invalid edit lost selection or input");
        var detectedMode=Control<TextBox>(w,"HostingDetectedMode");
        var detectedMap=Control<TextBox>(w,"HostingDetectedMap");
        Check(w.FindName("HostingGamemodeSource")==null && w.FindName("HostingMapSource")==null,"Manual map/mode selectors were retained");
        Check(detectedMode.Text=="Waiting for game" && detectedMap.Text=="Waiting for game","Missing game metadata should stay unknown");
        var collectStats = Control<CheckBox>(w, "HostingCollectStats");
        Check(collectStats.IsChecked == true, "New lobbies must collect stats by default");
        var code = Control<TextBox>(w, "HostingLobbyCode");
        var lobbyName = Control<TextBox>(w, "HostingLobbyName");
        Check(code.MaxLength == 6 && code.Width == 160 && lobbyName.MaxLength == 80 && code.IsReadOnly && lobbyName.IsReadOnly, "Lobby inputs have incorrect limits or code width");
        code.Text = "ABC123";
        Check(!Control<Button>(w, "HostingOpenLobbyButton").IsEnabled && !Control<Button>(w, "HostingCloseLobbyButton").IsEnabled, "Unconfigured app enabled lobby controls");
        using var http = new FakeHosting(); Set(w, "hostingTransport", http); Set(w, "hostingEndpointOverride", "https://bot.example/");
        void Session(string actor, char tokenLetter = 't',MainWindow? window=null)
        {
            var target=window??w;
            string root = Get<string>(target, "LibraryRoot"); var session = Call(target, "Session", root)!;
            Call(session, "Save", new JsonObject { ["token"] = new string(tokenLetter, 43), ["expiresAt"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 3600, ["user"] = new JsonObject { ["id"] = actor, ["displayName"] = "Fixture Host", ["discordId"] = "123456789012345678" } });
            Call(target, "RefreshSharingAccount");
        }
        Session(new string('a', 32)); Check(code.Text == "", "Sign-in replayed an old lobby code");
        var open = Control<Button>(w, "HostingOpenLobbyButton");
        var close = Control<Button>(w, "HostingCloseLobbyButton");
        lobbyName.Text = "Friday night";
        code.Text = "ABC12"; Check(!open.IsEnabled && !close.IsEnabled, "Incomplete code enabled lobby controls");
        Call(w,"ApplyHostingGameDetails",new HostingGameDetails("","","memory","ABC123","Friday games")); await Task.Delay(2200);
        Check(http.Calls.Count == 0 && open.IsEnabled && !close.IsEnabled, "Detection announced a lobby or failed to enable buttons");
        collectStats.IsChecked = false;
        await (Task)Call(w, "SendHostingAnnouncement", "open")!;
        Check(typeof(MainWindow).GetField("statisticsCollection", Flags)!.GetValue(w) == null && !collectStats.IsEnabled, "Lobby opt-out started collection or left its choice editable");
        Check(http.Calls.Count == 1 && (string?)http.Calls[0]["code"] == "ABC123" && (string?)http.Calls[0]["action"] == "open", "Open Lobby did not send the chosen code");
        Check((string?)http.Calls[0]["lobbyName"] == "Friday games" && http.Calls[0]["gamemode"] == null && http.Calls[0]["map"] == null, "Unset must omit gamemode and map");
        Check(!open.IsEnabled && close.IsEnabled && code.IsReadOnly && lobbyName.IsReadOnly, "Open lobby did not lock its details");
        await (Task)Call(w, "SpinHosting")!;
        Check(http.Calls.Count == 1, "Spin published while both fields were Unset");
        await (Task)Call(w, "SendHostingAnnouncement", "open")!;
        Check(http.Calls.Count == 1, "Repeated Open Lobby created another request");
        await (Task)Call(w,"SynchronizeHostingGameDetails",new HostingGameDetails("SWAT","Abyss","memory","NEW123","New game lobby"))!;
        Check(http.Calls.Count==1 && code.Text=="ABC123" && lobbyName.Text=="Friday games",
            "Detecting another lobby retargeted the existing announcement");
        await (Task)Call(w, "SendHostingAnnouncement", "close")!;
        Check(collectStats.IsChecked == true && collectStats.IsEnabled, "Closing a lobby must restore the checked default for the next lobby");
        Check((string?)http.Calls[1]["action"] == "close" && (string?)http.Calls[1]["code"] == "ABC123", "Close Lobby targeted the wrong action/code");
        Check(code.Text=="NEW123" && lobbyName.Text=="New game lobby","Closing the old announcement did not reveal the newly detected lobby");
        Check(Control<TextBlock>(w, "HostingAnnouncementStatus").Text == "Lobby closed in Discord." && open.IsEnabled && code.IsReadOnly, "Close confirmation or field unlock missing");
        await (Task)Call(w, "SendHostingAnnouncement", "open")!;
        Check(typeof(MainWindow).GetField("statisticsCollection", Flags)!.GetValue(w) != null, "Checked Open Lobby did not arm a statistics session");
        Check((string?)http.Calls[0]["requestId"] != (string?)http.Calls[2]["requestId"], "Reopening reused an old open request identity");
        http.Hold=new TaskCompletionSource<HttpResponseMessage>();
        var closingStats=(Task)Call(w,"SendHostingAnnouncement","close")!;await Task.Delay(20);
        Check(typeof(MainWindow).GetField("statisticsCollection",Flags)!.GetValue(w)==null,"Closing lobby did not stop stats before the network response");
        http.Hold.SetResult(new HttpResponseMessage(HttpStatusCode.NotFound){Content=new StringContent("{}")});await closingStats;http.Hold=null;
        Check(open.IsEnabled && code.IsReadOnly && Control<TextBlock>(w, "HostingAnnouncementStatus").Text.Contains("No recent announcement"), "Expired server receipt left lobby details permanently locked");
        Session(new string('a', 32), 'u'); Check(code.Text == "" && lobbyName.Text == "" && code.IsReadOnly, "Reauthentication retained lobby details from an old session");
        Session(new string('b', 32)); Check(code.Text == "", "Account switch retained another host's code");
        Call(w,"ApplyHostingGameDetails",new HostingGameDetails("","","memory","RETRY1","Friday games")); http.RateLimitOnce = true; collectStats.IsChecked = false;
        await (Task)Call(w, "SendHostingAnnouncement", "open")!; await Task.Delay(1200);
        Check(!collectStats.IsEnabled, "An attempted open must retain its stats choice across retries");
        collectStats.IsChecked = true; // Programmatic change must not alter the captured request choice.
        Check(http.Calls.Count(c => (string?)c["code"] == "RETRY1") == 1, "A failed lobby request retried without a button click");
        await (Task)Call(w, "SendHostingAnnouncement", "open")!;
        Check(typeof(MainWindow).GetField("statisticsCollection", Flags)!.GetValue(w) == null, "Retry changed the original stats opt-out");
        var retries = http.Calls.Where(c => (string?)c["code"] == "RETRY1").ToArray();
        Check(retries.Length == 2 && (string?)retries[0]["requestId"] == (string?)retries[1]["requestId"], "Manual retry changed its request identity");
        await (Task)Call(w, "SendHostingAnnouncement", "close")!;
        code.Text = "MODE12";
        Call(w,"ApplyHostingGameDetails",new HostingGameDetails("SWAT","Stadium","memory","MODE12","Friday games"));
        await (Task)Call(w,"SendHostingAnnouncement","open")!;
        Check((string?)http.Calls[^1]["gamemode"]=="SWAT" && (string?)http.Calls[^1]["map"]=="Stadium","Open omitted detected game details");
        Set(w,"hostingGameRetry",DateTime.MinValue);
        int beforeDetected=http.Calls.Count;
        await (Task)Call(w,"SynchronizeHostingGameDetails",new HostingGameDetails("King of the Hill","Abyss","memory"))!;
        Check(http.Calls.Count==beforeDetected+1 && (string?)http.Calls[^1]["gamemode"]=="King of the Hill" && (string?)http.Calls[^1]["map"]=="Abyss" && http.Calls[^1]["announcementId"]!=null,"Detected match change did not update the existing card");
        await (Task)Call(w,"SynchronizeHostingGameDetails",new HostingGameDetails("King of the Hill","Abyss","memory"))!;
        Check(http.Calls.Count==beforeDetected+1,"Unchanged memory fields sent duplicate updates");
        Set(w,"hostingGameRetry",DateTime.MinValue);
        await (Task)Call(w,"SynchronizeHostingGameDetails",new HostingGameDetails("Arena Royale","","memory"))!;
        Check((string?)http.Calls[^1]["gamemode"]=="Arena Royale" && (string?)http.Calls[^1]["map"]=="","Unknown custom/arena map retained the previous map or suppressed the detected mode");
        beforeDetected=http.Calls.Count-1;
        await (Task)Call(w,"SynchronizeHostingGameDetails",HostingGameDetails.Unknown)!;
        Check(detectedMode.Text=="Waiting for game" && http.Calls.Count==beforeDetected+1,"Unknown/transition data was advertised as a match");
        Call(w,"ApplyHostingGameDetails",new HostingGameDetails("Retry mode","Map B","memory"));http.FailOnce=HttpStatusCode.ServiceUnavailable;
        await (Task)Call(w,"SendHostingAnnouncement","update")!;string? updateRetryId=(string?)http.Calls[^1]["requestId"];
        await (Task)Call(w,"SendHostingAnnouncement","update")!;
        Check((string?)http.Calls[^1]["requestId"]==updateRetryId,"Details retry changed its request identity");
        int beforeSpin=http.Calls.Count;await (Task)Call(w,"SpinHosting")!;
        Check(http.Calls.Count==beforeSpin && detectedMap.Text=="Map B","Spin advertised a suggestion instead of the actual game");
        http.Hold=new TaskCompletionSource<HttpResponseMessage>();
        var updating=(Task)Call(w,"SendHostingAnnouncement","update")!;await Task.Delay(20);int updatingCount=http.Calls.Count;
        await (Task)Call(w,"SendHostingAnnouncement","update")!;
        Check(http.Calls.Count==updatingCount && !Control<Button>(w,"HostingSpinButton").IsEnabled,"Concurrent details updates were not serialized");
        http.Hold.SetResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("{\"status\":\"updated\",\"lobbyStatus\":\"open\",\"announcementId\":\""+http.CurrentAnnouncement+"\"}")});await updating;http.Hold=null;
        await (Task)Call(w,"SendHostingAnnouncement","close")!;
        int afterClose=http.Calls.Count;await (Task)Call(w,"SpinHosting")!;
        Check(http.Calls.Count==afterClose,"Spin reopened a closed lobby");
        Session(new string('g',32));
        http.Hold = new TaskCompletionSource<HttpResponseMessage>(); Call(w,"ApplyHostingGameDetails",new HostingGameDetails("","","memory","SLOW12","Slow lobby"));
        var pending = (Task)Call(w, "SendHostingAnnouncement", "open")!; await Task.Delay(20);
        Check(!open.IsEnabled && !close.IsEnabled && code.IsReadOnly, "In-flight lobby request left controls enabled");
        code.Clear();
        http.Hold.SetResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"status\":\"sent\"}") }); await pending; http.Hold = null;
        Check(Control<TextBlock>(w, "HostingAnnouncementStatus").Text.StartsWith("Create a custom lobby"), "Stale response replaced the cleared-code status");
        http.Hold = new TaskCompletionSource<HttpResponseMessage>(); Call(w,"ApplyHostingGameDetails",new HostingGameDetails("","","memory","SLOW13","Slow lobby"));
        pending = (Task)Call(w, "SendHostingAnnouncement", "open")!; await Task.Delay(20);
        Session(new string('c', 32));
        http.Hold.SetResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"status\":\"sent\"}") }); await pending; http.Hold = null;
        Check(code.Text == "" && !open.IsEnabled && !close.IsEnabled && code.IsReadOnly, "Late response crossed a session change");
        lobbyName.Text = "Friday games"; code.Text = "ABC123";
        Check(Control<Button>(w, "HostingSignInButton").Visibility == Visibility.Collapsed, "Sign-in button remained visible for a signed-in host");
        Call(w,"ApplyHostingGameDetails",new HostingGameDetails("Friday SWAT","Stadium","memory","ABC123","Friday games"));
        await CheckHostControls(w);
        await CheckJoinBalance(w);
        await CheckHostRotation(w);
        await CheckHostingBotSettings(w);
        await CheckBotTeamCorrections(w);
        await CheckAutomaticKicks(w);
        await CheckAutomaticLobbyClosure(w,http);
        await CheckLobbyCreation(w,http);
        await CheckTeamShuffling(w);
        await CheckCustomContentPicker(w);
        CheckEventReadPolicy(w);
        CheckTeamTables(w);
        Call(w, "RenderHostingRotation");
        Call(w,"ApplyHostingGameDetails",new HostingGameDetails("Team SWAT (Aeros)","Stadium V2","memory","ABC123","Friday games"){Controls=Get<HostControlState>(w,"hostControlState")});
        Call(w,"SetHostingCreationStatus","");
        Control<TextBlock>(w,"HostingAnnouncementStatus").Text = "Game lobby detected. Choose Open Lobby to announce it.";
        Control<TextBlock>(w,"HostingRotationStatus").Text = "";
        Control<ComboBox>(w,"HostingPreset").SelectedItem="Original";
        Call(w,"DisplayDraw",new HostingSpin("Takedown (OG)","Simulation Charlie"));
        Control<TextBlock>(w,"HostingRotationStatus").Text = "";
        var rootElement = (FrameworkElement)w.Content; w.Content = null;
        var render = new Border { Child = rootElement, Background = (Brush)new BrushConverter().ConvertFromString("#10152B")! }; System.Windows.Documents.TextElement.SetForeground(render, Brushes.White); System.Windows.Documents.TextElement.SetFontFamily(render, new FontFamily("Segoe UI")); System.Windows.Documents.TextElement.SetFontSize(render, 14);
        render.Measure(new Size(1350, 900)); render.Arrange(new Rect(0, 0, 1350, 900)); render.UpdateLayout();
        await Dispatcher.Yield(DispatcherPriority.Background);render.UpdateLayout();
        var bitmap = new RenderTargetBitmap(1350, 900, 96, 96, PixelFormats.Pbgra32); bitmap.Render(render); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap)); Directory.CreateDirectory("artifacts"); using (var file = File.Create("artifacts/sgl-hosting.png")) png.Save(file);
        var hostingScroll=(ScrollViewer)Control<TabItem>(w,"HostingTab").Content;
        hostingScroll.ScrollToVerticalOffset(520);render.UpdateLayout();await Dispatcher.Yield(DispatcherPriority.Background);render.UpdateLayout();
        bitmap=new RenderTargetBitmap(1350,900,96,96,PixelFormats.Pbgra32);bitmap.Render(render);png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));using(var file=File.Create("artifacts/sgl-host-controls.png"))png.Save(file);
        Check(Get<List<DataGrid>>(w,"hostRosterTables")[0].Columns[0].ActualWidth>300,"Player roster failed to fill the available width");
        hostingScroll.ScrollToVerticalOffset(0);render.UpdateLayout();
        render.Measure(new Size(1000, 700)); render.Arrange(new Rect(0, 0, 1000, 700)); render.UpdateLayout();
        Check(code.ActualWidth == 160 && lobbyName.ActualWidth > 350 && lobbyName.ActualWidth + code.ActualWidth < 805, "Lobby inputs exceed narrow workspace or the code box stretches");
        Check(Math.Abs(detectedMode.TranslatePoint(new Point(0,0),render).Y-detectedMap.TranslatePoint(new Point(0,0),render).Y)<1 && detectedMode.ActualWidth>140 && detectedMap.ActualWidth>140,"Detected mode/map must share a row at narrow width");
        var createControls=Control<WrapPanel>(w,"HostingCreateControls");var oldCreateVisibility=createControls.Visibility;createControls.Visibility=Visibility.Visible;render.UpdateLayout();
        var createButton=Control<Button>(w,"HostCreateLobbyButton");var autoStart=Control<CheckBox>(w,"HostingStartAfterCreate");
        var createPosition=createButton.TranslatePoint(new Point(0,0),render);var optionPosition=autoStart.TranslatePoint(new Point(0,0),render);
        Check(createPosition.Y<lobbyName.TranslatePoint(new Point(0,0),render).Y&&optionPosition.X>createPosition.X+createButton.ActualWidth&&optionPosition.X+autoStart.ActualWidth<1000,"Top-level create controls overflow or appear below lobby details at narrow width");
        createControls.Visibility=oldCreateVisibility;render.UpdateLayout();
        render.Child = null; w.Content = rootElement;
        Set(w,"hostingOpenCode","RECO12");Set(w,"hostingAnnouncementId",new string('e',32));
        collectStats.IsChecked=false;Call(w,"SaveHostingRecovery");
        var rotationStart=Control<CheckBox>(w,"HostingStartAfterRotation");
        rotationStart.IsChecked=false;Call(w,"HostingStartAfterRotationChanged",rotationStart,new RoutedEventArgs());
        w.Close();
        http.CurrentAnnouncement=new string('e',32);
        http.Recovery=new JsonObject{["status"]="open",["code"]="RECO12",["announcementId"]=http.CurrentAnnouncement,["lobbyName"]="Restored lobby",["gamemode"]="Custom A",["map"]="Map B"};
        var restored=new MainWindow(["--data",data,"--cloud-save",cloud,"--no-update","--no-mod-refresh","--no-host-reconnect"]);

        Check(Control<CheckBox>(restored,"HostingStartAfterRotation").IsChecked==false,"Manual rotation start did not survive restart");
        Check(Control<CheckBox>(restored,"HostingStartAfterCreate").IsChecked==true,"Saved automatic-start preference did not survive restart");
        Check(Control<CheckBox>(restored,"HostingShuffleTeams").IsChecked==false,"Team shuffle opt-out did not survive restart");
        Check(File.ReadAllText(existingScoreboardStatus)=="retained collector runtime status","Startup repair replaced existing collector status");
        Set(restored,"hostingTransport",http);Set(restored,"hostingEndpointOverride","https://bot.example/");
        int beforeReconnect=http.Calls.Count;
        await (Task)Call(restored,"ReconnectHostingLobby")!;
        Check(Control<TextBox>(restored,"HostingLobbyCode").Text=="RECO12" && Control<TextBox>(restored,"HostingLobbyCode").IsReadOnly,"Restart did not restore the open lobby");
        Check(Control<Button>(restored,"HostingUpdateGamemodeButton").IsEnabled && Control<TextBox>(restored,"HostingDetectedMode").Text=="Waiting for game","Recovery inferred current game state from an old announcement");
        Check(http.Calls.Count==beforeReconnect && typeof(MainWindow).GetField("statisticsCollection",Flags)!.GetValue(restored)==null && Control<CheckBox>(restored,"HostingCollectStats").IsChecked==false,"Recovery posted another announcement or silently enabled statistics");
        await (Task)Call(restored,"SendHostingAnnouncement","update")!;
        Check((string?)http.Calls[^1]["announcementId"]==new string('e',32) && (string?)http.Calls[^1]["action"]=="update","Recovered lobby update did not target the original announcement");
        await (Task)Call(restored,"SendHostingAnnouncement","close")!;
        Check(Get<string>(restored,"hostingOpenCode")=="","Recovered lobby did not close");
        http.GetHold=new TaskCompletionSource<HttpResponseMessage>();
        var reconnect=(Task)Call(restored,"ReconnectHostingLobby")!;
        Session(new string('z',32),window:restored);
        http.GetHold.SetResult(new(HttpStatusCode.OK){Content=new StringContent(http.Recovery.ToJsonString())});
        await reconnect;http.GetHold=null;
        Check(Control<TextBox>(restored,"HostingLobbyCode").Text=="" && Get<string>(restored,"hostingOpenCode")=="","Late recovery response crossed an account change");
        restored.Close();
    }
    static async Task CheckAutomaticLobbyClosure(MainWindow w,FakeHosting http)
    {
        var now=DateTimeOffset.UtcNow;
        Set(w,"hostControlClock",(Func<DateTimeOffset>)(()=>now));
        HostingMembership Member(string state="member")=>new(state,"ABC123","fixture-instance"){
            RuntimeSession="fixture-runtime",ObservationId=Guid.NewGuid().ToString("N"),CapturedAt=now};
        void Open(char id)
        {
            Set(w,"hostingOpenCode","ABC123");Set(w,"hostingAnnouncementId",new string(id,32));http.CurrentAnnouncement=new string(id,32);
            Control<TextBox>(w,"HostingLobbyName").Text="Fixture lobby";
        }
        async Task Observe(HostingMembership? m)=>await (Task)Call(w,"CheckHostingAutomaticClose",m)!;
        int before=http.Calls.Count;
        Open('a');await Observe(Member());now=now.AddSeconds(10);await Observe(null);await Observe(Member());
        Check(http.Calls.Count==before,"Temporary absence closed an announcement");
        now=now.AddSeconds(10);await Observe(Member());
        Check(http.Calls.Count==before+1 && (string?)http.Calls[^1]["action"]=="close" && (string?)http.Calls[^1]["announcementId"]==new string('a',32),"Ownership loss did not close the exact announcement");
        await Observe(Member());Check(http.Calls.Count==before+1,"Automatic closure posted a duplicate");
        Open('b');await Observe(Member("none"));now=now.AddSeconds(10);http.FailOnce=HttpStatusCode.ServiceUnavailable;
        await Observe(Member("none"));string request=(string)http.Calls[^1]["requestId"]!;
        int sent=http.Calls.Count;now=now.AddSeconds(10);await Observe(null);
        Check(http.Calls.Count==sent,"Unavailable service retried before backoff");
        now=now.AddSeconds(21);await Observe(null);
        Check(http.Calls.Count==sent+1 && (string?)http.Calls[^1]["requestId"]==request && Get<string>(w,"hostingOpenCode")=="","Close retry changed identity or did not recover");
        Open('c');await Observe(Member());now=now.AddSeconds(10);http.FailOnce=HttpStatusCode.Conflict;await Observe(Member());
        sent=http.Calls.Count;now=now.AddSeconds(120);await Observe(null);
        Check(http.Calls.Count==sent && Control<TextBlock>(w,"HostingAnnouncementStatus").Text.Contains("Close Lobby"),"Uncertain close retried without review");
        Open('d');await Observe(Member());now=now.AddSeconds(10);Set(w,"hostingLobbyBusy",true);await Observe(Member());
        Check(http.Calls.Count==sent,"Close overlapped an in-flight announcement request");
        Set(w,"hostingLobbyBusy",false);await Observe(Member());
        Check(http.Calls.Count==sent+1,"Confirmed departure was not closed after the in-flight request");
        Set(w,"hostingOpenCode","");Set(w,"hostingAnnouncementId",null);
        Set(w,"hostControlClock",(Func<DateTimeOffset>)(()=>DateTimeOffset.UtcNow));
        Call(w,"ApplyHostingGameDetails",new HostingGameDetails("Friday SWAT","Stadium","memory","ABC123","Friday games"));
    }
    static async Task CheckLobbyCreation(MainWindow w,FakeHosting http)
    {
        var menu=new HostControlState("menu","creation-instance","","",0,null,[],[],["create"],""){RuntimeSession="creation-runtime",CreationSupported=true};
        Set(w,"hostControlGame",new StatisticsGameSession(123,DateTimeOffset.UtcNow,"fixture",StatisticsScoreboard.VerifiedGameBuild));
        string actor=Get<string>(w,"hostingActor");
        void Menu(){Call(w,"StopStatistics");Set(w,"hostingOpenCode","");Set(w,"hostingAnnouncementId",null);Call(w,"ApplyHostingGameDetails",new HostingGameDetails("","","memory"){Controls=menu});}
        var button=Control<Button>(w,"HostCreateLobbyButton");var options=Control<CheckBox>(w,"HostingStartAfterCreate");
        Check(((FrameworkElement)button.Parent).Name=="HostingCreateControls","Create lobby remained inside game controls");
        Menu();Check(button.IsEnabled && Control<WrapPanel>(w,"HostingCreateControls").Visibility==Visibility.Visible,"Verified menu did not enable top-level creation");
        Call(w,"ApplyHostingGameDetails",new HostingGameDetails("","","memory"){Membership=new("member","OTHER1","")});
        Check(Control<WrapPanel>(w,"HostingCreateControls").Visibility==Visibility.Collapsed&&!button.IsEnabled,"Create was offered while joined to another host's lobby");
        Menu();Set(w,"hostingOpenCode","OLD123");Call(w,"RefreshHostingLobbyButtons");
        Check(Control<WrapPanel>(w,"HostingCreateControls").Visibility==Visibility.Collapsed,"Create was offered with an existing Discord lobby");Menu();
        Set(w,"hostingActor",null);Call(w,"RefreshHostingLobbyButtons");Check(!button.IsEnabled,"Create allowed an unannounced lobby while signed out");Set(w,"hostingActor",actor);Call(w,"RefreshHostingLobbyButtons");
        Check(options.IsChecked==false,"Automatic match start must be an opt-in choice");
        options.IsChecked=true;Call(w,"HostingStartAfterCreateChanged",options,new RoutedEventArgs());
        Check((bool?)SGL.Core.Json.Read(File.ReadAllText(Path.Combine(Get<string>(w,"dataRoot"),"settings.json")))["hostingStartAfterCreate"]==true,"Auto-start preference was not saved");
        foreach(bool autoStart in new[]{false,true})
        {
            Menu();options.IsChecked=autoStart;Control<CheckBox>(w,"HostingCollectStats").IsChecked=false;
            var response=new TaskCompletionSource<HostControlResult>();string mode="",map="",request=new(autoStart?'d':'c',32);int sends=0,starts=0,posts=http.Calls.Count;bool armed=false;
            Set(w,"hostControlStatsArm",(Func<string,string,CancellationToken,Task>)((a,c,t)=>{Check(a==actor&&c=="NEW123","Stats armed for the wrong created lobby");armed=true;return Task.CompletedTask;}));
            Set(w,"hostControlTransport",(Func<StatisticsGameSession,HostControlState,string,string,string,string,CancellationToken,Task<HostControlResult>>)
                ((g,state,action,target,value,reason,cancel)=>{
                    if(action=="start"){Check(armed&&http.Calls.Count==posts+1&&Get<string>(w,"hostingOpenCode")=="NEW123","Match started before announcement and stats readiness");starts++;return Task.FromResult(new HostControlResult("requested","Starting"){RequestId=new('e',32)});}
                    Check(action=="create"&&target.Length>0&&value.Length>0,"Creation omitted its rotation matchup");sends++;mode=target;map=value;return response.Task;}));
            await (Task)Call(w,"SpinHosting")!;
            var preview = Get<HostingSpin>(w,"hostingResult");
            var pending=(Task)Call(w,"CreateHostingLobby")!;
            Check(ReferenceEquals(preview,Get<HostingSpin>(w,"hostingResult")) && Control<TextBlock>(w,"HostingSpinMap").Text==map && mode.Length>0,
                "Lobby creation rerolled the displayed preview");
            Check(!button.IsEnabled&&!options.IsEnabled&&!Control<Button>(w,"HostingSpinButton").IsEnabled&&!Control<ComboBox>(w,"HostingPreset").IsEnabled,"Pending creation allowed conflicting inputs");
            await (Task)Call(w,"CreateHostingLobby")!;Check(sends==1,"Creation click was duplicated");
            response.SetResult(new("requested","Creating"){RequestId=request});await pending;
            Check(Get<HostingLobbyCreation?>(w,"hostingCreation")!=null && http.Calls.Count==posts,"Sending a create request was mistaken for a confirmed lobby");
            var lobby=menu with{Phase="lobby",Code="NEW123",Actions=["start","select"],Selection=new(request,"verified","Created")};
            Call(w,"ApplyHostingGameDetails",new HostingGameDetails("","","memory","NEW123",HostingLobbyCreation.DefaultName){Controls=lobby with {Selection=null}});
            Call(w,"TickHostingCreation");
            Check(http.Calls.Count==posts&&starts==0&&sends==1&&!armed,"Lobby appeared before the rotation selection was confirmed");
            Call(w,"ApplyHostingGameDetails",new HostingGameDetails("","","memory","NEW123",HostingLobbyCreation.DefaultName){Controls=lobby});
            Check(Control<WrapPanel>(w,"HostingCreateControls").Visibility==Visibility.Collapsed,"Create controls remained visible in an open game lobby");
            Call(w,"TickHostingCreation");await Get<Task>(w,"hostingCreationCompletion");Call(w,"TickHostingCreation");
            Check(Get<HostingLobbyCreation?>(w,"hostingCreation")==null,"Created lobby finalization did not finish");
            Check(Get<HostingSpin?>(w,"hostingResult")==null,"A used lobby draw remained queued for next match");
            Check(http.Calls.Count==posts+1&&(string?)http.Calls[^1]["action"]=="open"&&sends==1,"Created lobby was not announced exactly once");
            Check(armed&&Control<CheckBox>(w,"HostingCollectStats").IsChecked==true&&Get<bool>(w,"statisticsWanted"),"Created lobby did not enable statistics by default");
            Check(starts==(autoStart?1:0),"Auto-start choice was ignored or start was duplicated");
        }
        // Network failure preserves the game lobby but cannot start it.
        Menu();options.IsChecked=true;http.FailOnce=HttpStatusCode.ServiceUnavailable;int failedStarts=0;
        Set(w,"hostControlTransport",(Func<StatisticsGameSession,HostControlState,string,string,string,string,CancellationToken,Task<HostControlResult>>)
            ((g,s,a,t,v,r,c)=>{if(a=="start")failedStarts++;return Task.FromResult(new HostControlResult("requested","Creating"){RequestId=new('f',32)});}));
        await (Task)Call(w,"CreateHostingLobby")!;
        Call(w,"ApplyHostingGameDetails",new HostingGameDetails("","","memory","BAD123",HostingLobbyCreation.DefaultName){Controls=menu with{Phase="lobby",Code="BAD123",Actions=["start"],Selection=new(new('f',32),"verified","Created")}});
        Call(w,"TickHostingCreation");await Get<Task>(w,"hostingCreationCompletion");
        Check(failedStarts==0&&Control<TextBlock>(w,"HostingCreateStatus").Text.Contains("not confirmed"),"Failed Discord announcement still started a match");
        // Stats readiness failure likewise blocks automatic start.
        Menu();Set(w,"hostControlStatsArm",(Func<string,string,CancellationToken,Task>)((a,c,t)=>Task.FromException(new InvalidOperationException("Stats not ready"))));
        await (Task)Call(w,"CreateHostingLobby")!;
        Call(w,"ApplyHostingGameDetails",new HostingGameDetails("","","memory","BAD123",HostingLobbyCreation.DefaultName){Controls=menu with{Phase="lobby",Code="BAD123",Actions=["start"],Selection=new(new('f',32),"verified","Created")}});
        Call(w,"TickHostingCreation");await Get<Task>(w,"hostingCreationCompletion");
        Check(failedStarts==0&&Control<TextBlock>(w,"HostingCreateStatus").Text.Contains("Stats not ready"),"Unready statistics still allowed automatic start");
        // A slow Discord response cannot duplicate the post or start a different lobby.
        foreach(bool changed in new[]{false,true})
        {
            Menu();int posts=http.Calls.Count,starts=0;bool armed=false;
            Set(w,"hostControlStatsArm",(Func<string,string,CancellationToken,Task>)((a,c,t)=>{armed=true;return Task.CompletedTask;}));
            Set(w,"hostControlTransport",(Func<StatisticsGameSession,HostControlState,string,string,string,string,CancellationToken,Task<HostControlResult>>)
                ((g,s,a,t,v,r,c)=>{if(a=="start"){Check(armed,"Slow announcement started before stats");starts++;}return Task.FromResult(new HostControlResult("requested","Requested"){RequestId=new('f',32)});}));
            await (Task)Call(w,"CreateHostingLobby")!;
            http.Hold=new TaskCompletionSource<HttpResponseMessage>();
            Call(w,"ApplyHostingGameDetails",new HostingGameDetails("","","memory","SLOW12",HostingLobbyCreation.DefaultName){Controls=menu with{Phase="lobby",Code="SLOW12",Actions=["start"],Selection=new(new('f',32),"verified","Created")}});
            Call(w,"TickHostingCreation");var completion=Get<Task>(w,"hostingCreationCompletion");
            Call(w,"TickHostingCreation");await (Task)Call(w,"CreateHostingLobby")!;
            Check(http.Calls.Count==posts+1&&starts==0&&!completion.IsCompleted,"Pending announcement was duplicated or started the game early");
            if(changed)Call(w,"ApplyHostingGameDetails",new HostingGameDetails("","","memory","OTHER1","Other lobby"){Controls=menu with{Phase="lobby",Code="OTHER1",Actions=["start"]}});
            http.Hold.SetResult(new(HttpStatusCode.OK){Content=new StringContent(new JsonObject{["status"]="sent",["lobbyStatus"]="open",["messageId"]="123456789012345678",["announcementId"]=(string?)http.Calls[^1]["requestId"]}.ToJsonString())});
            await completion;http.Hold=null;
            Check(starts==(changed?0:1)&&http.Calls.Count==posts+1,"Delayed announcement started a changed lobby or repeated a request");
        }
        Menu();options.IsChecked=false;Set(w,"hostControlStatsArm",null);Set(w,"hostControlTransport",null);
    }
    static async Task CheckTeamShuffling(MainWindow w)
    {
        var option=Control<CheckBox>(w,"HostingShuffleTeams");option.IsChecked=true;
        var game=new StatisticsGameSession(123,DateTimeOffset.UtcNow,"fixture",StatisticsScoreboard.VerifiedGameBuild);Set(w,"hostControlGame",game);
        var lobby=new HostControlState("lobby","shuffle-instance","","SHUF12",1,0,
            [new("host","Host",0,false,true,false),new("a","A",0,false,false,false),new("b","B",0,false,false,false),new("c","C",0,false,false,false),new("s","Spectator",255,false,false,true)],
            [new(0,"Alpha",false),new(1,"Bravo",false),new(255,"Spectators",true)],["start","team","select","shuffle"],"")
            {RuntimeSession="shuffle-runtime",IsFreeForAll=false,TeamShuffleSupported=true,RotationSupported=true};
        void Apply(HostControlState s)=>Call(w,"ApplyHostingGameDetails",new HostingGameDetails("TDM","Map","memory",s.Code,"Test"){Controls=s});
        foreach(string scenario in new[]{"verified","optout","ffa","rejected","changed","joined","settling","cancelled"})
        {
            option.IsChecked=scenario!="optout";var native=lobby with{IsFreeForAll=scenario=="ffa"};Apply(native);
            int starts=0,reads=0,moves=0;var actions=new List<string>();var previous=native;
            Set(w,"hostShuffleRead",(Func<StatisticsGameSession,CancellationToken,Task<HostingGameDetails>>)((g,c)=>{
                reads++;var s=scenario=="changed"?native with{Code="OTHER1"}:scenario=="joined"?native with{Players=native.Players.Append(new("new","New",1,false,false,false)).ToArray()}:scenario=="settling"&&reads==1?previous:native;
                return Task.FromResult(new HostingGameDetails("TDM","Map","memory",s.Code,"Test"){Controls=s});}));
            Set(w,"hostControlTransport",(Func<StatisticsGameSession,HostControlState,string,string,string,string,CancellationToken,Task<HostControlResult>>)((g,s,a,t,v,r,c)=>{
                actions.Add(a);Check(!option.IsEnabled,"Shuffle preference changed during native writes");
                if(a=="start") {starts++;if(scenario is "verified" or "settling")Check(reads>0&&native.Players.Count(p=>p.TeamId==0)==2&&native.Players.Count(p=>p.TeamId==1)==2,"Match started before shuffle verification");}
                else {Check(a=="shuffle"&&t==""&&v==""&&r=="","Shuffle moved spectators or omitted its dispatch guard");moves++;
                    if(scenario=="rejected")return Task.FromResult(new HostControlResult("unconfirmed","No confirmation"));
                    if(scenario=="cancelled")Get<CancellationTokenSource>(w,"hostControlCancel").Cancel();
                    native=native with{Players=native.Players.Select(p=>p.Id is "b" or "c"?p with{TeamId=1}:p).ToArray()};}
                return Task.FromResult(new HostControlResult("requested","Requested"));}));
            var response=await (Task<HostControlResult?>)Call(w,"RunHostControl","start","","","")!;
            bool blocked=scenario is "rejected" or "changed" or "joined" or "cancelled";
            Check(starts==(blocked?0:1),"Unsafe or missing start after shuffle: "+scenario);
            Check(moves==(scenario is "optout" or "ffa"?0:1),"Shuffle moves were repeated or skipped: "+scenario);
            Check(!blocked||response is null or {Status:"rejected"},"Shuffle failure was reported as a successful start");
            Check(reads==(scenario is "optout" or "ffa" or "rejected" or "cancelled"?0:scenario=="settling"?3:scenario is "changed" or "joined"?1:2),"Unexpected verification reads: "+scenario);
        }
        // Automatic Next uses the same verified shuffle before its start.
        option.IsChecked=true;Control<CheckBox>(w,"HostingCollectStats").IsChecked=false;
        var rotationState=lobby;Apply(rotationState);int rotationMoves=0,rotationStarts=0;
        Set(w,"hostShuffleRead",(Func<StatisticsGameSession,CancellationToken,Task<HostingGameDetails>>)((g,c)=>Task.FromResult(new HostingGameDetails("TDM","Map","memory",rotationState.Code,"Test"){Controls=rotationState})));
        Set(w,"hostControlTransport",(Func<StatisticsGameSession,HostControlState,string,string,string,string,CancellationToken,Task<HostControlResult>>)((g,s,a,t,v,r,c)=>{
            if(a=="shuffle"){rotationMoves++;rotationState=rotationState with{Players=rotationState.Players.Select(p=>p.Id is "b" or "c"?p with{TeamId=1}:p).ToArray()};}
            if(a=="start"){rotationStarts++;Check(rotationMoves==1,"Rotation started before team shuffling");}
            return Task.FromResult(new HostControlResult("requested","Requested"){RequestId=new('a',32)});}));
        var now=DateTimeOffset.UtcNow;Set(w,"hostControlClock",(Func<DateTimeOffset>)(()=>now));
        Set(w,"hostingResult",new HostingSpin("Custom A","Map A"));Call(w,"BeginHostingRotation",false);
        await (Task)Call(w,"TickHostingRotation")!;now=now.AddSeconds(2);await (Task)Call(w,"TickHostingRotation")!;
        rotationState=rotationState with{Selection=new(new('a',32),"verified","Selected")};Apply(rotationState);await (Task)Call(w,"TickHostingRotation")!;
        Check(rotationStarts==1&&rotationMoves==1,"Next match did not shuffle and start once");Call(w,"HostingCancelRotation",w,new RoutedEventArgs());
        option.IsChecked=false;Call(w,"HostingShuffleTeamsChanged",option,new RoutedEventArgs());
        Set(w,"hostShuffleRead",null);Set(w,"hostControlTransport",null);Set(w,"hostControlClock",(Func<DateTimeOffset>)(()=>DateTimeOffset.UtcNow));
    }
    static async Task CheckCustomContentPicker(MainWindow w)
    {
        var map=new SavedMap("ncs-test-portaltown","Portaltown","Author","","hash");
        var installed=new GameSnapshot("fixture",new JsonObject(),[new("mode-id","Sticky Fists KOTH",new JsonObject(),"","hash")]){Maps=[map,map with{Id="ncs-test-portaltown-2",Author="Other"}]};
        var rotation=HostingRotation.Defaults()["Original"].Copy();var dialog=new HostingContentWindow(rotation,installed);
        var root=(FrameworkElement)dialog.Content;dialog.Content=null;
        var border=new Border{Child=root};border.Measure(new Size(760,520));border.Arrange(new Rect(0,0,760,520));border.UpdateLayout();
        static IEnumerable<T> Find<T>(DependencyObject root) where T:DependencyObject
        {
            if(root is T match)yield return match;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var child in Find<T>(VisualTreeHelper.GetChild(root,i)))yield return child;
        }
        Check(Find<CheckBox>(border).Count(c=>System.Windows.Automation.AutomationProperties.GetName(c)=="Portaltown")==2,"Picker merged same-named maps");
        var mode=Find<CheckBox>(border).Single(c=>System.Windows.Automation.AutomationProperties.GetName(c)=="Sticky Fists KOTH");mode.IsChecked=true;
        var chosenMap=Find<CheckBox>(border).First(c=>System.Windows.Automation.AutomationProperties.GetName(c)=="Portaltown");chosenMap.IsChecked=true;
        var editor=(HostingRotationEditor)typeof(HostingContentWindow).GetField("editor",Flags)!.GetValue(dialog)!;
        var search=Find<TextBox>(border).Single(c=>System.Windows.Automation.AutomationProperties.GetName(c)=="Search Maps");
        search.Text="no match";border.UpdateLayout();await Dispatcher.Yield(DispatcherPriority.Background);
        Check(editor.Maps.Single(m=>m.Pools.Count>0).FileId==map.Id,"Filtering cleared a selected map");
        search.Clear();border.UpdateLayout();await Dispatcher.Yield(DispatcherPriority.Background);
        Check(Find<CheckBox>(border).First(c=>System.Windows.Automation.AutomationProperties.GetName(c)=="Portaltown").IsChecked==true,"Search lost its checked map when restored");
        var listName=Find<TextBox>(border).Single(c=>System.Windows.Automation.AutomationProperties.GetName(c)=="Map list name");
        listName.Text="Event maps";
        var result=editor.Build();
        Check(result.Assignments["Sticky Fists KOTH"].Contains("Event maps")&&result.MapSelection(result.MapLists["Event maps"].Single(),installed.Maps).FileId==map.Id,"Picker selection did not create a playable custom rotation");
        var filter=Find<ComboBox>(border).Single(c=>System.Windows.Automation.AutomationProperties.GetName(c)=="Maps source");
        filter.SelectedItem="Official";border.UpdateLayout();
        Check(Find<CheckBox>(border).Any(c=>System.Windows.Automation.AutomationProperties.GetName(c)=="Split Worlds") &&
            !Find<CheckBox>(border).Any(c=>System.Windows.Automation.AutomationProperties.GetName(c)=="Portaltown"),"Source filter mixed map sources");
        Call(dialog,"NewList",w,new RoutedEventArgs());border.UpdateLayout();
        Check(editor.Pools.Count==2 && editor.Maps.All(m=>!m.Pools.Contains(editor.Pools[1])),"New list inherited previous selections");
        Call(dialog,"RemoveList",w,new RoutedEventArgs());border.UpdateLayout();
        Check(editor.Build().MapLists["Event maps"].Count==1,"List switching lost earlier edits");
        var add=Find<Button>(border).Single(b=>(string?)b.Content=="Save playlist");Check(add.TranslatePoint(new Point(0,0),border).Y+add.ActualHeight<=520,"Picker action clipped at minimum height");
        border.Child=null;dialog.Content=root;dialog.Close();
        Check(Control<Button>(w,"HostingAddContentButton")!=null,"Rotation editor is inaccessible");
        var pools=Get<Dictionary<string,HostingRotation>>(w,"hostingRotations");string preset=(string)Control<ComboBox>(w,"HostingPreset").SelectedItem;
        var previous=pools[preset];var previousSnapshot=Get<GameSnapshot?>(w,"snapshot");
        var custom=new HostingRotation{Gamemodes=["Sticky Fists KOTH"],MapLists=new(){["Placeholder"]=["Academy"]},Assignments=[]};
        custom.AddContent(["Sticky Fists KOTH"],installed.Maps,"Custom maps");pools[preset]=custom;Set(w,"snapshot",installed);
        var game=new StatisticsGameSession(123,DateTimeOffset.UtcNow,"fixture",StatisticsScoreboard.VerifiedGameBuild);Set(w,"hostControlGame",game);
        var menu=new HostControlState("menu","custom-instance","","",0,null,[],[],["create"],""){RuntimeSession="custom-runtime",CreationSupported=true};
        Call(w,"ApplyHostingGameDetails",new HostingGameDetails("","","memory"){Controls=menu});int creates=0,selects=0;
        Set(w,"hostControlTransport",(Func<StatisticsGameSession,HostControlState,string,string,string,string,CancellationToken,Task<HostControlResult>>)((g,s,a,t,v,r,c)=>{
            Check(t=="Sticky Fists KOTH"&&v=="Portaltown"&&installed.Maps.Any(m=>m.Id==r),"Custom selection lost the saved mode, real map name or exact map identity");
            if(a=="create")creates++;else {Check(a=="select"&&r==installed.Maps[1].Id,"Next match used a display alias or wrong same-named custom map");selects++;}
            return Task.FromResult(new HostControlResult("requested","Requested"){RequestId=new('a',32)});}));
        await (Task)Call(w,"CreateHostingLobby")!;Check(creates==1,"Custom content did not reach native lobby creation");Set(w,"hostingCreation",null);
        var lobby=menu with{Phase="lobby",Code="CUST12",Actions=["select","start"],RotationSupported=true};Call(w,"ApplyHostingGameDetails",new HostingGameDetails("","","memory","CUST12","Custom"){Controls=lobby});
        Set(w,"hostingResult",new HostingSpin("Sticky Fists KOTH",custom.MapLists["Custom maps"][1]));
        var now=DateTimeOffset.UtcNow;Set(w,"hostControlClock",(Func<DateTimeOffset>)(()=>now));Call(w,"BeginHostingRotation",false);
        await (Task)Call(w,"TickHostingRotation")!;now=now.AddSeconds(2);await (Task)Call(w,"TickHostingRotation")!;Check(selects==1,"Custom content did not reach native rotation");
        Call(w,"HostingCancelRotation",w,new RoutedEventArgs());pools[preset]=previous;Set(w,"snapshot",previousSnapshot);Set(w,"hostControlTransport",null);Set(w,"hostControlClock",(Func<DateTimeOffset>)(()=>DateTimeOffset.UtcNow));
    }
    sealed class FakeHosting : HttpMessageHandler
    {
        public List<JsonObject> Calls = []; public string? CurrentAnnouncement; public bool RateLimitOnce; public HttpStatusCode? FailOnce; public TaskCompletionSource<HttpResponseMessage>? Hold,GetHold; public JsonObject? Recovery;
        public string BanResponse="""{"revision":0,"bans":[]}""";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if(request.RequestUri?.AbsolutePath=="/bans")
            {
                Check(request.Headers.Authorization?.Scheme=="Bearer" && request.Method==HttpMethod.Get,"Invalid global ban sync");
                return new(HttpStatusCode.OK){Content=new StringContent(BanResponse)};
            }
            if(request.Method==HttpMethod.Get)return GetHold!=null?await GetHold.Task:new(HttpStatusCode.OK){Content=new StringContent(Recovery?.ToJsonString()??"{\"status\":\"none\"}")};
            Calls.Add(Json.Read(await request.Content!.ReadAsStringAsync()).AsObject());
            if (Hold != null) return await Hold.Task;
            if (FailOnce is HttpStatusCode status) { FailOnce = null; return new(status) { Content = new StringContent("{}") }; }
            if (RateLimitOnce) { RateLimitOnce = false; return new(HttpStatusCode.TooManyRequests) { Content = new StringContent("{\"retryAfter\":1}") }; }
            string? action = (string?)Calls[^1]["action"];
            bool closed = action == "close";
            if (action == "open") CurrentAnnouncement = (string?)Calls[^1]["requestId"];
            return new(HttpStatusCode.OK) { Content = new StringContent(new JsonObject { ["status"] = closed ? "closed" : action == "update" ? "updated" : "sent", ["lobbyStatus"] = closed ? "closed" : "open", ["messageId"] = "123456789012345678", ["announcementId"] = CurrentAnnouncement }.ToJsonString()) };
        }
    }
}
