using System.Text.Json.Nodes;
using System.Windows;
using SGL.Core;

namespace SGL.Desktop;

public partial class MainWindow
{
    bool loadingRotation;
    bool CanEditRotation => !loadingRotation && hostingRotationRun == null && hostingCreation == null
        && !hostingCreationCompleting && !hostControlBusy;

    async void AddHostingContent(object sender, RoutedEventArgs e) => await EditHostingRotation(false);
    async void NewHostingPreset(object sender, RoutedEventArgs e) => await EditHostingRotation(true);

    void SharePlaylists(object sender, RoutedEventArgs e)
    {
        if (!CanEditRotation) return;
        try
        {
            var target = CurrentHostingRotation;
            var installed = snapshot ?? new GameSnapshot("", new JsonObject(), []);
            var current = SharedPlaylist.Create((string)HostingPreset.SelectedItem, target, installed);
            using var client = new LibraryClient(LibraryRoot, (string?)Session(LibraryRoot).Load()?["token"], sharingTransport);
            var library = new PlaylistLibraryWindow(client, installed, current, hostingRotations.Keys.ToArray()) { Owner=this };
            if (library.ShowDialog() != true || library.Result is not {} copy) return;
            if (!CanEditRotation || !ReferenceEquals(target, CurrentHostingRotation))
                throw new InvalidOperationException("The playlist changed. Open the library again to import.");
            HostingEdit(() =>
            {
                if (hostingRotations.Count >= 64) throw new InvalidOperationException("Keep up to 64 playlists.");
                var name = copy.UniqueName(hostingRotations.Keys);
                hostingRotations.Add(name, copy.Playlist);
                renderingHosting = true;
                HostingPreset.ItemsSource = hostingRotations.Keys.ToArray();
                HostingPreset.SelectedItem = name;
                renderingHosting = false;
                SaveHostingRotation("Playlist imported.");
            });
        }
        catch (Exception error) { HostingSpinStatus.Text = error.Message; }
    }

    async Task EditHostingRotation(bool create)
    {
        if (!CanEditRotation) return;
        try
        {
            if (create && hostingRotations.Count >= 64) throw new InvalidOperationException("Up to 64 playlists are supported.");
            string key = (string)HostingPreset.SelectedItem;
            var selected = CurrentHostingRotation;
            var saves = store;
            loadingRotation = true;
            RefreshRotationButtons();
            HostingSpinStatus.Text = "Loading playlist…";
            var installed = snapshot ?? new GameSnapshot("", new JsonObject(), []);
            string warning = "";
            try
            {
                if (saves == null) warning = "Choose a CloudSave folder in Settings to load installed content.";
                else
                {
                    // Reuse the verified snapshot when the index is unchanged. Opening
                    // the picker should not rehash hundreds of binary map archives.
                    var manifest = await File.ReadAllBytesAsync(saves.ManifestPath);
                    if (Json.Hash(manifest) != installed.ManifestHash) installed = await Task.Run(saves.Read);
                }
            }
            catch (Exception error) { warning = "Could not refresh installed content. " + error.Message; }
            loadingRotation = false;
            RefreshRotationButtons();
            HostingSpinStatus.Text = "";
            bool Current() => !statisticsClosed && saves == store && CanEditRotation && (string?)HostingPreset.SelectedItem == key
                && ReferenceEquals(selected, CurrentHostingRotation);
            if (!Current()) return;
            var dialog = new HostingContentWindow(selected, installed, create ? null : key, hostingRotations.Keys.ToArray()) { Owner = this };
            if (warning.Length > 0) dialog.Notice.Text = warning;
            if (dialog.ShowDialog() != true) return;
            if (!Current()) throw new InvalidOperationException("The playlist changed during editing. No changes were saved.");
            HostingEdit(() =>
            {
                string name = dialog.PresetName!;
                hostingRotations[name] = dialog.Result!;
                renderingHosting = true;
                HostingPreset.ItemsSource = hostingRotations.Keys.ToArray();
                HostingPreset.SelectedItem = name;
                renderingHosting = false;
                if (warning.Length == 0 && saves != null) snapshot = installed;
                SaveHostingRotation("Playlist saved.");
            });
        }
        catch (Exception error) { HostingSpinStatus.Text = error.Message; }
        finally { loadingRotation = false; RefreshRotationButtons(); }
    }
}
