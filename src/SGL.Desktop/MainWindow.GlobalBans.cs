using System.Text.Json.Nodes;
using System.Windows;
using SGL.Core;

namespace SGL.Desktop;

public partial class MainWindow
{
    CancellationTokenSource? banRequest;
    long banRevision = -1;
    DateTime nextBanSync, banValidUntil;
    bool HasGlobalBans => hostingActor != null && banRevision >= 0 && DateTime.UtcNow < banValidUntil;
    bool CanEditGlobalBans => HasGlobalBans && banRequest == null;

    bool GloballyBanned(string account)
    {
        string key = GlobalBanList.Fingerprint(account);
        return hostBans.Any(b => b.Fingerprint == key);
    }

    void ResetGlobalBans()
    {
        banRequest?.Cancel();
        banRequest = null;
        banRevision = -1;
        nextBanSync = banValidUntil = DateTime.MinValue;
        hostBanAttempts.Clear();
        HostBanList.ItemsSource = hostBans = [];
        HostBanStatus.Text = hostingActor == null ? "Sign in with Discord to view global bans." : "Refresh to load global bans.";
        HostBanRefreshButton.IsEnabled = hostingActor != null;
        HostBanPlayerButton.IsEnabled = HostUnbanButton.IsEnabled = false;
    }

    async void OpenHostBans(object sender, RoutedEventArgs e)
    {
        if (hostingReady && (!HasGlobalBans || DateTime.UtcNow >= nextBanSync)) await SyncGlobalBans();
    }
    async void RefreshGlobalBans(object sender, RoutedEventArgs e) => await SyncGlobalBans();

    async Task SyncGlobalBans(JsonObject? change = null)
    {
        if (banRequest != null || hostingActor == null || statisticsClosed || string.IsNullOrEmpty(HostingEndpoint)) return;
        using var request = new CancellationTokenSource();
        banRequest = request;
        bool Current() => banRequest == request && !request.IsCancellationRequested && !statisticsClosed;
        RefreshHostControlButtons();
        if (!HasGlobalBans || change != null) HostBanStatus.Text = change == null ? "Loading global bans…" : "Saving global ban list…";
        try
        {
            var session = Session(LibraryRoot).Load();
            if ((string?)session?["user"]?["id"] != hostingActor || (string?)session?["token"] is not string token ||
                SGL.Core.Json.Hash(System.Text.Encoding.UTF8.GetBytes(token)) != hostingSessionKey)
            {
                RefreshHostingAccount();
                return;
            }
            var result = await GlobalBanList.Sync(HostingEndpoint, token, change, request.Token, hostingTransport);
            if (!Current()) return;
            string? selected = (HostBanList.SelectedItem as HostBan)?.Fingerprint;
            bool changed = result.Revision != banRevision;
            banRevision = result.Revision;
            banValidUntil = DateTime.UtcNow.AddMinutes(2);
            nextBanSync = DateTime.UtcNow.AddMinutes(1);
            if (changed)
            {
                HostBanList.ItemsSource = hostBans = result.Bans;
                HostBanList.SelectedItem = hostBans.FirstOrDefault(b => b.Fingerprint == selected);
                if (hostBans.Length == 0) hostBanAttempts.Clear();
                // Only request a fresh roster when a new rule may affect a player here.
                if (hostRosterRows.Any(r => r.AccountId is string id && GloballyBanned(id)))
                    RequestHostingMemoryRefresh();
            }
            HostBanStatus.Text = $"{hostBans.Length} global bans · Synced {DateTime.Now:t}";
            if (change != null) HostControlStatus.Text = (string?)change["action"] == "ban"
                ? "Global ban saved. Checking the roster…" : "Global ban removed.";
        }
        catch (Exception error)
        {
            if (!Current()) return;
            bool denied = error is HostingApiException { Status: System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden };
            if (denied || change != null || !HasGlobalBans)
            {
                HostBanList.ItemsSource = hostBans = [];
                banRevision = -1;
            }
            nextBanSync = DateTime.UtcNow.AddSeconds(denied ? 60 : 15);
            HostBanStatus.Text = (error is HostingApiException ? error.Message : "Could not sync global bans.") +
                (HasGlobalBans ? " Using the last synced list temporarily." : " Global enforcement paused.");
            if (change != null) HostControlStatus.Text = "Change unconfirmed. " + HostBanStatus.Text;
        }
        finally
        {
            if (banRequest == request)
            {
                banRequest = null;
                if (!statisticsClosed) RefreshHostControlButtons();
            }
        }
    }

    async void HostBanPlayer(object sender, RoutedEventArgs e)
    {
        if (!CanEditGlobalBans || !HostBanPlayerButton.IsEnabled || hostSelectedPlayer is not HostPlayerRow p ||
            p.AccountId == null || p.Player.IsBot || p.Player.IsHost) return;
        var revision = banRevision;
        var session = hostingSessionKey;
        string reason = HostPlayerReason.Text.Trim();
        if (MessageBox.Show(this, $"Ban {p.Name} from all participating SGL lobbies? Other authorized hosts will see the name and reason.",
            "Global ban", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        if (!CanEditGlobalBans || revision != banRevision || session != hostingSessionKey || p.AccountId != hostSelectedPlayer?.AccountId)
        {
            HostControlStatus.Text = "The roster or ban list changed. Review the player and try again.";
            return;
        }
        await SyncGlobalBans(new JsonObject { ["action"]="ban", ["revision"]=revision,
            ["fingerprint"]=GlobalBanList.Fingerprint(p.AccountId), ["name"]=p.Name, ["reason"]=reason });
    }

    async void HostUnbanPlayer(object sender, RoutedEventArgs e)
    {
        if (!CanEditGlobalBans || HostBanList.SelectedItem is not HostBan ban) return;
        var revision = banRevision;
        var session = hostingSessionKey;
        if (MessageBox.Show(this, $"Remove the global ban for {ban.Name} ({ban.Fingerprint[..8]}) across all participating SGL lobbies?",
            "Remove global ban", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        if (!CanEditGlobalBans || revision != banRevision || session != hostingSessionKey)
        {
            HostBanStatus.Text = "The list changed. Review it and try again.";
            return;
        }
        await SyncGlobalBans(new JsonObject { ["action"]="unban", ["revision"]=revision, ["fingerprint"]=ban.Fingerprint });
    }
}
