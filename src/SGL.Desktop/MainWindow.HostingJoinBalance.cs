using System.Globalization;
using SGL.Core;

namespace SGL.Desktop;

public partial class MainWindow
{
    readonly HostingJoinBalance joinBalance = new();

    async Task<bool> BalanceHostingJoin()
    {
        var state = hostControlState;
        if (statisticsClosed || hostControlGame == null ||
            hostControlBusy || hostKickPending != null || hostingCreation != null || hostingCreationCompleting ||
            hostingRotationRun != null || state.Phase == "match" && state.Experience != "Experience.Name.Primary")
            return false;

        // Balance people first. The bot policy fills around their assignments.
        var move = joinBalance.Take(state, humansOnly: true);
        if (move == null) return false;
        await RunHostControl("team", move.Player.Id, move.Destination.ToString(CultureInfo.InvariantCulture), move.Guard);
        return true;
    }
}
