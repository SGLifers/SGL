using System.Windows;
using System.Windows.Controls;
using SGL.Core;

namespace SGL.Desktop;

public partial class HostingContentWindow : Window
{
    readonly HostingChoicePicker modes, maps;
    readonly HostingRotationEditor editor;
    readonly string[] reserved;
    public HostingRotation? Result { get; private set; }
    public string? PresetName { get; private set; }

    public HostingContentWindow(HostingRotation rotation, GameSnapshot snapshot, string? preset = null, string[]? existing = null)
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height;
        MaxWidth = SystemParameters.WorkArea.Width;
        reserved = existing ?? [];
        PresetName = preset;
        Heading.Text = preset == null ? "New rotation" : "Edit rotation · " + preset;
        PresetInput.Visibility = preset == null ? Visibility.Visible : Visibility.Collapsed;
        if (preset == null) Loaded += (_, _) => NewPreset.Focus();
        editor = new(rotation, snapshot, preset == null);
        ModePane.Content = modes = new("Gamemodes", editor.Gamemodes, ["Official", "Custom", "Group"]);
        MapPane.Content = maps = new("Maps", editor.Maps, ["Official", "Community", "Me"]);
        SelectPool(editor.Pools[0]);
        Notice.Text = "Saving resets draw history and turns off automatic rotation.";
    }

    void SelectPool(HostingRotationEditor.Pool pool)
    {
        PoolSelect.ItemsSource = editor.Pools.ToArray();
        PoolSelect.SelectedItem = pool;
        Remove.IsEnabled = editor.Pools.Count > 1;
    }

    void PoolChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PoolSelect.SelectedItem is not HostingRotationEditor.Pool pool) return;
        ListName.Text = pool.Name;
        modes.ShowPool(pool);
        maps.ShowPool(pool);
    }

    void RenameList(object sender, TextChangedEventArgs e)
    {
        if (PoolSelect.SelectedItem is not HostingRotationEditor.Pool pool || pool.Name == ListName.Text) return;
        pool.Name = ListName.Text;
        PoolSelect.Items.Refresh();
    }

    void NewList(object sender, RoutedEventArgs e)
    {
        int n = 1;
        while (editor.Pools.Any(p => p.Name == $"Map list {n}")) n++;
        var pool = new HostingRotationEditor.Pool($"Map list {n}");
        editor.Pools.Add(pool);
        SelectPool(pool);
        ListName.Focus();
        ListName.SelectAll();
    }

    void RemoveList(object sender, RoutedEventArgs e)
    {
        if (editor.Pools.Count <= 1 || PoolSelect.SelectedItem is not HostingRotationEditor.Pool pool) return;
        editor.Pools.Remove(pool);
        SelectPool(editor.Pools[0]);
    }

    void Save(object sender, RoutedEventArgs e)
    {
        try
        {
            string name = PresetName ?? HostingRotation.Name(NewPreset.Text);
            if (PresetName == null && reserved.Contains(name, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException("Choose a unique rotation name.");
            Result = editor.Build();
            PresetName = name;
            DialogResult = true;
        }
        catch (Exception error) { Notice.Text = error.Message; }
    }
}
