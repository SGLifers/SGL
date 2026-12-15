using System.Windows;
using SGL.Core;

namespace SGL.Desktop;

public partial class MainWindow
{
    Func<StatisticsGameSession,CancellationToken,Task<HostingGameDetails>>? hostShuffleRead=null;
    Func<int,int>? hostShuffleDraw=null;
    void HostingShuffleTeamsChanged(object sender,RoutedEventArgs e)
    {
        if(!hostingReady)return;
        try {var prefs=Preferences();prefs["hostingShuffleTeams"]=HostingShuffleTeams.IsChecked==true;SGL.Core.Json.Atomic(Path.Combine(dataRoot,"settings.json"),prefs.ToJsonString());}
        catch(Exception error){HostingRotationStatus.Text="Team shuffle choice could not be saved: "+error.Message;}
    }
    async Task ShuffleHostingTeams(StatisticsGameSession game,HostControlState state,CancellationToken cancel)
    {
        if(HostingShuffleTeams.IsChecked!=true)return;
        var shuffle=new HostingTeamShuffle(state,hostShuffleDraw);
        if(shuffle.Skipped || shuffle.Moves.Length==0)return;
        HostControlStatus.Text="Shuffling teams before the next match…";
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancel);deadline.CancelAfter(TimeSpan.FromSeconds(25));
        var send=hostControlTransport??hostControlClient.Execute;
        foreach(var move in shuffle.Moves)
        {
            deadline.Token.ThrowIfCancellationRequested();
            if(statisticsClosed)throw new OperationCanceledException();
            shuffle.Validate(hostControlState);
            var result=await send(game,hostControlState,"team",move.PlayerId,move.TeamId.ToString(System.Globalization.CultureInfo.InvariantCulture),"SGL-SHUFFLE",deadline.Token);
            if(result.Status is not ("requested" or "verified"))
                throw new InvalidOperationException("Team shuffle was not confirmed. No match was started; no move was retried. "+result.Message);
        }
        // This bounded verification happens only in the lobby. Do not depend on
        // the timer: rotation may itself be awaited by the current Hosting read.
        while(true)
        {
            deadline.Token.ThrowIfCancellationRequested();
            if(statisticsClosed)throw new OperationCanceledException();
            shuffle.Validate(hostControlState);
            var details=await (hostShuffleRead?.Invoke(game,deadline.Token)??hostingGameReader.ReadAsync(game,cancel:deadline.Token));
            if(statisticsClosed)throw new OperationCanceledException();
            var fresh=details.Controls??HostControlState.Unavailable();
            shuffle.Validate(fresh);
            ApplyHostingGameDetails(details);
            shuffle.Validate(hostControlState);
            if(shuffle.Verified(hostControlState))return;
            await Task.Delay(200,deadline.Token);
        }
    }
}
