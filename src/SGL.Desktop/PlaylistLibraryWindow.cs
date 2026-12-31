using System.Windows;
using System.Windows.Controls;
using System.IO;
using SGL.Core;

namespace SGL.Desktop;

public partial class PlaylistLibraryWindow : Window
{
    readonly LibraryClient client;
    readonly GameSnapshot installed;
    readonly SharedPlaylist local;
    readonly string[] names;
    readonly List<LibraryItem> results = [];
    readonly CancellationTokenSource stop = new();
    string? cursor;
    int generation;
    bool publishing;
    SharedPlaylist? preview;
    public SharedPlaylist? Result { get; private set; }

    public PlaylistLibraryWindow(LibraryClient client, GameSnapshot installed, SharedPlaylist local, string[] names)
    {
        InitializeComponent();
        this.client = client; this.installed = installed; this.local = local; this.names = names;
        MaxHeight = SystemParameters.WorkArea.Height;
        Closed += (_,_) => { generation++; stop.Cancel(); };
        PublishButton.IsEnabled = client.SessionToken != null;
        ShowPlaylist(null);
        Loaded += (_,_) => Scope.SelectedIndex = 0;
    }

    void ShowPlaylist(SharedPlaylist? item)
    {
        var shown = item ?? local;
        var review = shown.Review(installed);
        preview = item;
        Subtitle.Text = item == null ? "CURRENT PLAYLIST" : "IMPORT AS";
        TitleText.Text = item == null ? local.Name : shown.UniqueName(names);
        Details.Text = review;
        UseButton.Visibility = BackButton.Visibility = item == null ? Visibility.Collapsed : Visibility.Visible;
        ShareControls.Visibility = item != null ? Visibility.Collapsed : Visibility.Visible;
    }

    void Filter(object? sender = null, TextChangedEventArgs? e = null)
    {
        Hint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Items.ItemsSource = results.Where(i => i.Matches(Search.Text.Trim())).ToArray();
        More.Visibility = cursor == null ? Visibility.Collapsed : Visibility.Visible;
    }
    void Selected(object sender, SelectionChangedEventArgs e)
    {
        ReviewButton.IsEnabled = Items.SelectedItem is LibraryItem;
        UpdateButton.Visibility = Scope.SelectedIndex == 1 && Items.SelectedItem is LibraryItem ? Visibility.Visible : Visibility.Collapsed;
        if (preview != null) ShowPlaylist(null);
        if (Items.SelectedItem is LibraryItem owned && Scope.SelectedIndex == 1) Public.IsChecked = (string?)owned.Json["visibility"] == "public";
    }
    async void ScopeChanged(object sender, SelectionChangedEventArgs e) => await Load(false);
    async void RefreshList(object sender, RoutedEventArgs e) => await Load(false);
    async void LoadMore(object sender, RoutedEventArgs e) => await Load(true);
    async Task Load(bool append)
    {
        int id = ++generation;
        bool mine = Scope.SelectedIndex == 1;
        if (!append) { cursor = null; results.Clear(); Filter(); }
        if (mine && client.SessionToken == null) { Status.Text = "Sign in with Discord from Hosting to view your uploads."; return; }
        More.IsEnabled = false;
        Status.Text = "Loading playlists…";
        try
        {
            for (int page=0; page<10; page++)
            {
                var data = await client.List(mine,"playlist",cursor,stop.Token);
                if (id != generation) return;
                foreach (var item in data.Items)
                    if (item.Kind == "playlist" && !results.Any(x => x.Id == item.Id)) results.Add(item);
                cursor = data.Cursor;
                if (data.Items.Length > 0 || cursor == null) break;
            }
            Filter();
            Status.Text = client.SessionToken == null ? "Sign in with Discord from Hosting to publish." :
                results.Count == 0 ? (cursor == null ? "No playlists here yet." : "Load more to continue searching.") : "";
        }
        catch (Exception error) { if (id == generation) Status.Text = error.Message; }
        finally { if (id == generation) More.IsEnabled = true; }
    }

    async void Review(object sender, RoutedEventArgs e)
    {
        if (Items.SelectedItem is not LibraryItem item) return;
        int id = ++generation;
        Status.Text = "Checking playlist…";
        try
        {
            var result = await client.DownloadPlaylist(item, stop.Token);
            if (generation != id || !ReferenceEquals(Items.SelectedItem, item)) return;
            ShowPlaylist(result);
            Status.Text = $"By {item.OwnerName} · Saving switches playlists and turns off automatic play.";
        }
        catch (Exception error) { if (id == generation) Status.Text = error.Message; }
        finally { More.IsEnabled = true; }
    }
    async void Publish(object sender, RoutedEventArgs e) => await Submit(null);
    async void UpdateUpload(object sender, RoutedEventArgs e)
    {
        if (Scope.SelectedIndex == 1 && Items.SelectedItem is LibraryItem item) await Submit(item);
    }
    async Task Submit(LibraryItem? previous)
    {
        if (publishing || client.SessionToken == null || preview != null) return;
        bool visible = Public.IsChecked == true;
        string action = previous == null ? "Publish" : $"Replace “{previous.Title}” with";
        if (MessageBox.Show(this,$"{action} “{local.Name}” as a {(visible ? "public" : "private")} playlist?\nOnly map lists, mode selections and their links will be shared.",
            "Share playlist", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        publishing = true; ShareControls.IsEnabled = false;
        Status.Text = "Publishing…";
        try
        {
            if (previous != null && !LibraryClient.ValidId(previous.Id)) throw new InvalidDataException("Invalid playlist.");
            await client.Send(previous == null ? "items" : $"items/{previous.Id}/revisions",local.Publication(visible, previous),stop.Token);
            if (stop.IsCancellationRequested) return;
            if (Scope.SelectedIndex != 1) Scope.SelectedIndex = 1;
            else await Load(false);
            Status.Text = $"Published “{local.Name}”.";
        }
        catch (Exception error) { Status.Text = error.Message; }
        finally { publishing = false; ShareControls.IsEnabled = true; }
    }

    void ImportFile(object sender, RoutedEventArgs e)
    {
        var picker = new Microsoft.Win32.OpenFileDialog { Filter="SGL playlist|*.sglplaylist" };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            if (new FileInfo(picker.FileName).Length > SharedPlaylist.MaxBytes) throw new InvalidDataException("Playlist exceeds 512 KB.");
            generation++; More.IsEnabled = true; Items.UnselectAll();
            ShowPlaylist(SharedPlaylist.Read(File.ReadAllBytes(picker.FileName)));
            Status.Text = "Saving switches playlists and turns off automatic play.";
        }
        catch (Exception error) { Status.Text = error.Message; }
    }
    void ExportFile(object sender, RoutedEventArgs e)
    {
        var picker = new Microsoft.Win32.SaveFileDialog { Filter="SGL playlist|*.sglplaylist", DefaultExt=".sglplaylist",
            FileName=string.Concat(local.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) };
        if (picker.ShowDialog(this) != true) return;
        try { File.WriteAllBytes(picker.FileName,local.Bytes()); Status.Text = "Playlist exported."; }
        catch (Exception error) { Status.Text = error.Message; }
    }
    void Back(object sender, RoutedEventArgs e) { ShowPlaylist(null); Status.Text = ""; }
    void Use(object sender, RoutedEventArgs e)
    {
        if (preview == null || publishing) return;
        Result = preview with { Name=preview.UniqueName(names) };
        DialogResult = true;
    }
}
