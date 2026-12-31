using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using SGL.Core;
namespace SGL.Desktop;

public partial class MainWindow
{
    void ChooseUploads(IEnumerable<string> maps, IEnumerable<string> modes)
    {
        var mapIds = maps.ToHashSet();
        var modeIds = modes.ToHashSet();
        UploadMaps.ItemsSource = snapshot?.Maps.OrderBy(m => m.Name).ToArray();
        UploadModes.ItemsSource = snapshot?.Modes.OrderBy(m => m.Name).ToArray();
        foreach (var item in UploadMaps.Items.OfType<SavedMap>().Where(m => mapIds.Contains(m.Id)))
            UploadMaps.SelectedItems.Add(item);
        foreach (var item in UploadModes.Items.OfType<SavedMode>().Where(m => modeIds.Contains(m.Id)))
            UploadModes.SelectedItems.Add(item);
        ShowUploadOptions();
    }

    void ClearUploads(object sender, RoutedEventArgs e)
    {
        UploadMaps.UnselectAll();
        UploadModes.UnselectAll();
    }
    void UploadSelectionChanged(object sender, SelectionChangedEventArgs e) => ShowUploadOptions();
    void ShowUploadOptions()
    {
        if (ExportUpload == null || PublishKind.SelectedItem == null) return;
        bool pack = ShareKind == "mapPack", batch = ShareKind == "batch";
        SingleMapPanel.Visibility = ShareKind is "map" or "bundle" ? Visibility.Visible : Visibility.Collapsed;
        PublishModeLabel.Visibility = PublishMode.Visibility = ShareKind is "mode" or "bundle" ? Visibility.Visible : Visibility.Collapsed;
        PublicationOptions.Visibility = ExportUpload.Visibility = batch ? Visibility.Collapsed : Visibility.Visible;
        BundleHint.Visibility = ShareKind == "bundle" ? Visibility.Visible : Visibility.Collapsed;
        MultiPublishPanel.Visibility = batch || pack ? Visibility.Visible : Visibility.Collapsed;
        UploadModesColumn.Width = new GridLength(batch ? 1 : 0, GridUnitType.Star);
        UploadModeList.Visibility = batch ? Visibility.Visible : Visibility.Collapsed;
        MultiPublishHint.Text = pack
            ? "Choose 2–20 maps, up to 128 MB total. The first selected map supplies the cover. Publishing also shares the individual maps at the chosen visibility."
            : "Choose up to 20 saved items. Each keeps its own name. The description and visibility apply to all items.";
        int maps = UploadMaps.SelectedItems.Count, modes = batch ? UploadModes.SelectedItems.Count : 0;
        UploadCount.Text = pack ? $"{maps} of 20 maps" : $"{maps} maps · {modes} gamemodes";
        bool valid = pack ? maps is >= 2 and <= SharedPackages.MaximumMaps : !batch || maps + modes is >= 1 and <= SharedPackages.MaximumMaps;
        ExportUpload.IsEnabled = SubmitUpload.IsEnabled = valid;
        SubmitUpload.Content = pack ? "Publish map pack" : batch ? $"Publish separately ({maps + modes})" : "Publish";
    }

    void ShareInstalledModes(object sender, RoutedEventArgs e) => Run(() =>
    {
        var modes = SelectedModes;
        if (modes.Length == 0) return;
        NavigateToContent("mode", "mine");
        ResetPublicationForm("mode");
        ShowPublicationForm();
        if (modes.Length == 1) PublishMode.SelectedValue = modes[0].Id;
        else
        {
            ChooseUploads([], modes.Select(m => m.Id));
            PublishKind.SelectedIndex = 3;
        }
    });

    void SelectPackMembers(LibraryRevision revision)
    {
        var ids = new List<string>();
        if (revision.Json["content"]?["maps"] is not JsonArray maps) return;
        foreach (var entry in maps)
        {
            string item = (string)entry!["itemId"]!;
            var record = SharedState.Installed(LibraryRoot, item) ??
                SharedState.PublicationForItem(LibraryRoot.TrimEnd('/') + "/#" + SignedInUser, item);
            if (record?["localFileId"] is JsonValue id) ids.Add(id.ToString());
        }
        ChooseUploads(ids, []);
        LibraryStatus.Text = $"Matched {UploadMaps.SelectedItems.Count} of {maps.Count} pack maps on this PC. Review the complete selection before publishing.";
    }

    sealed record UploadChoice(string Name, string Kind, Func<PublishSource> Read);
    UploadChoice[] UploadChoices(string kind)
    {
        var maps = UploadMaps.SelectedItems.Cast<SavedMap>().ToArray();
        var modes = kind == "batch" ? UploadModes.SelectedItems.Cast<SavedMode>().ToArray() : [];
        if (maps.Length + modes.Length is < 1 or > SharedPackages.MaximumMaps || kind == "mapPack" && maps.Length < 2)
            throw new InvalidDataException("Choose up to 20 items. A map pack needs at least two maps.");
        if (kind == "mapPack" && maps.Sum(m => new FileInfo(m.ArchivePath).Length) > Maps.MaximumArchive)
            throw new InvalidDataException("Map packs are limited to 128 MB in total.");
        return maps.Select(m => new UploadChoice(m.Name, "map", () => LocalMapSource(m)))
            .Concat(modes.Select(m => new UploadChoice(m.Name, "mode", () => LocalModeSource(new(m.Id, m.Name))))).ToArray();
    }
}
