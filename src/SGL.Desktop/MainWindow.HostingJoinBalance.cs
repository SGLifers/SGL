using System.Globalization;
using System.Windows;
using SGL.Core;

namespace SGL.Desktop;

public partial class MainWindow
{
    readonly HostingJoinBalance joinBalance = new();

    void HostBalanceJoinsChanged(object sender, RoutedEventArgs e)
    {
        joinBalance.Reset();
        if (HostBalanceJoins.IsChecked == true) joinBalance.Observe(hostControlState, hostControlClock());
        try
        {
            var prefs = Preferences();
            prefs["hostBalanceJoins"] = HostBalanceJoins.IsChecked == true;
            SGL.Core.Json.Atomic(Path.Combine(dataRoot,"settings.json"), prefs.ToJsonString());
        }
        catch (Exception error) { HostControlStatus.Text = "Could not save team balancing preference: " + error.Message; }
    }

    async Task<bool> BalanceHostingJoin()
    {
        var state = hostControlState;
        if (HostBalanceJoins.IsChecked != true || statisticsClosed || hostControlGame == null ||
            hostControlBusy || hostKickPending != null || hostingCreation != null || hostingCreationCompleting ||
            hostingRotationRun != null || state.Phase == "match" && state.Experience != "Experience.Name.Primary")
            return false;

        // Movable bots fill around the humans on the next roster refresh.
        // Fixed bots already occupy slots and count toward the destination size.
        bool movableBots = rememberedHostingBots?.AutoRebalance ?? state.BotAutoRebalance == true;
        var move = joinBalance.Take(state, movableBots);
        if (move == null) return false;
        await RunHostControl("team", move.Player.Id, move.Destination.ToString(CultureInfo.InvariantCulture), move.Guard);
        return true;
    }
}
