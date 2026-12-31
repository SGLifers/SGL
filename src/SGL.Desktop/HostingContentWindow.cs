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
        Heading.Text = preset ?? "New playlist";
        CoverTitle.Text = (preset ?? "New playlist").ToUpperInvariant();
        NewPreset.TextChanged += (_,_) => CoverTitle.Text = string.IsNullOrWhiteSpace(NewPreset.Text) ? "NEW PLAYLIST" : NewPreset.Text.ToUpperInvariant();
        PresetInput.Visibility = preset == null ? Visibility.Visible : Visibility.Collapsed;
        if (preset == null) Loaded += (_, _) => NewPreset.Focus();
        editor = new(rotation, snapshot, preset == null);
        ModePane.Content = modes = new("Gamemodes", editor.Gamemodes, ["Official", "Custom", "Group"]);
        MapPane.Content = maps = new("Maps", editor.Maps, ["Official", "Community", "Me"]);
        modes.Highlighted += Describe;
        maps.CountChanged += UpdateCounts;
        modes.CountChanged += UpdateCounts;
        SelectPool(editor.Pools[0]);
        Notice.Text = "Saving resets recent picks and turns off autoplay.";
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
        Describe(editor.Gamemodes.FirstOrDefault(c => c.Pools.Contains(pool)) ?? editor.Gamemodes[0]);
    }

    void FitLayout(object sender, SizeChangedEventArgs e)
    {
        Cover.Visibility = e.NewSize.Width < 965 ? Visibility.Collapsed : Visibility.Visible;
        Cover.Width = Math.Clamp(e.NewSize.Width * .23, 212, 320);
    }

    void UpdateCounts()
    {
        if (PoolSelect.SelectedItem is not HostingRotationEditor.Pool pool) return;
        int selected = editor.Gamemodes.Count(c => c.Pools.Contains(pool));
        ModeCount.Text = $"{selected} / {editor.Gamemodes.Count}";
        CoverStats.Text = $"{selected} MODES    /    {editor.Maps.Count(c => c.Pools.Contains(pool))} MAPS";
    }

    void Describe(HostingRotationEditor.Choice choice)
    {
        ModeName.Text = choice.Name.ToUpperInvariant();
        var name = choice.Name.ToLowerInvariant();
        ModeDescription.Text = choice.Source switch
        {
            "Custom" => "Custom gamemode · Hosts need a saved mode with this name.",
            "Other" => "Check availability before starting this playlist.",
            "Group" => "One entry in the playlist. Each draw picks one of the three factions at random.",
            _ when name.Contains("arena royale") => "Fight to be the last team standing as the arena shrinks.",
            _ when name.Contains("shotty") => "Switch between shotgun and sniper as the distance changes.",
            _ when name.Contains("fiesta") => "Adapt to a randomized weapon loadout each time you spawn.",
            _ when name.Contains("big head") => "Line up sniper shots against opponents with enlarged heads.",
            _ when name.Contains("takedown") => "Eliminate the opposing team before they respawn. Each death increases the wait to return.",
            _ when name.Contains("king of the hill") => "Control the active hill to score points. Move with the objective and keep opponents out.",
            _ when name.Contains("domination") => "Capture and hold control points to score for your team.",
            _ when name.Contains("gun game") => "Earn kills to advance through the weapon sequence.",
            _ when name.Contains("one in the chamber") => "Make your shot count. Eliminate an opponent to earn another round.",
            _ when name.Contains("splitball") => "Carry the ball and defend your carrier to score for your team.",
            _ when name.Contains("deathmatch") => "Score points by eliminating opponents. Reach the score limit or lead when time runs out.",
            _ when name.Contains("swat") => "Aim for the head in a precision-focused team match.",
            _ => "Official gamemode · Select maps for this list below."
        };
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
                throw new InvalidOperationException("Choose a unique playlist name.");
            Result = editor.Build();
            PresetName = name;
            DialogResult = true;
        }
        catch (Exception error) { Notice.Text = error.Message; }
    }
}
