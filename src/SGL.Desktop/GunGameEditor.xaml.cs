using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using SGL.Core;

namespace SGL.Desktop;

public partial class GunGameEditor : UserControl
{
    JsonObject mode = null!;
    RuleContext phase = null!;
    RuleContext? other;
    JsonArray kits = new();
    Action changed = null!;
    Action<Action> run = null!;
    Func<string, bool> confirm = null!;

    public GunGameEditor() => InitializeComponent();

    public void Open(JsonObject payload, RuleContext rule, Action markDirty, Action<Action> guard, Func<string, bool> ask)
    {
        mode = payload;
        phase = rule;
        changed = markDirty;
        run = guard;
        confirm = ask;
        other = Configuration.Rules(mode).FirstOrDefault(r => r.Id != phase.Id);
        Copy.Visibility = other == null ? Visibility.Collapsed : Visibility.Visible;
        Copy.Content = other?.Name == "Standard Rules" ? "Copy to Standard" : $"Copy to {other?.Name}";
        try
        {
            kits = GunGame.Read(mode, phase.Id);
            Tools.Visibility = Labels.Visibility = Stages.Visibility = Visibility.Visible;
            Error.Visibility = Visibility.Collapsed;
            Refresh(0);
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or InvalidCastException)
        {
            Tools.Visibility = Labels.Visibility = Stages.Visibility = Visibility.Collapsed;
            Error.Text = $"Cannot edit this progression. {ex.Message}";
            Error.Visibility = Visibility.Visible;
        }
    }

    void Refresh(int index)
    {
        var limit = GunGame.Limit(mode, phase.Id);
        Summary.Text = $"{kits.Count} stage{(kits.Count == 1 ? "" : "s")}   ·   Score limit {limit?.ToString() ?? "off"}" +
            (limit == kits.Count ? "   ·   Follows stage count" : "");
        Sync.Visibility = limit == kits.Count ? Visibility.Collapsed : Visibility.Visible;
        Add.IsEnabled = kits.Count < GunGame.MaxStages;
        Shuffle.IsEnabled = kits.Count > 1;
        Stages.ItemsSource = kits.Select((kit, i) => new Row(this, kit!, i, kits.Count)).ToArray();
        Stages.SelectedIndex = Math.Clamp(index, 0, kits.Count - 1);
        Stages.ScrollIntoView(Stages.SelectedItem);
    }

    void Commit(int index, bool sync = false)
    {
        GunGame.Save(mode, phase.Id, kits, sync);
        changed();
        Refresh(index);
    }

    void AddStage(object sender, RoutedEventArgs e) => run(() =>
    {
        kits.Add(GunGame.Default()[0]!.DeepClone());
        Commit(kits.Count - 1);
    });

    void ShuffleStages(object sender, RoutedEventArgs e) => run(() =>
    {
        var order = kits.ToArray();
        Random.Shared.Shuffle(order);
        kits.Clear();
        foreach (var kit in order) kits.Add(kit);
        Commit(0);
    });

    void Replace(object sender, RoutedEventArgs e) => run(() =>
    {
        var next = sender == All ? GunGame.AllGuns() : GunGame.Default();
        if (JsonNode.DeepEquals(next, kits) || !confirm($"Replace all {phase.Name} stages with the {next.Count}-stage {(sender == All ? "All Guns" : "default")} sequence?")) return;
        kits = next;
        Commit(0);
    });

    void SyncLimit(object sender, RoutedEventArgs e) => run(() => Commit(Stages.SelectedIndex, true));

    void CopyStages(object sender, RoutedEventArgs e) => run(() =>
    {
        if (other == null || !confirm($"Replace the {other.Name} progression with these {kits.Count} stages? A matching score limit will follow the new count.")) return;
        GunGame.Save(mode, other.Id, kits);
        changed();
    });

    void EditRow(object sender, RoutedEventArgs e) => run(() =>
    {
        if (sender is not Button { DataContext: Row row, Tag: string action } || !row.IsCurrent) return;
        int at = row.Number - 1;
        var kit = kits[at]!;
        switch (action)
        {
            case "Up" when row.CanMoveUp:
            case "Down" when row.CanMoveDown:
                kits.RemoveAt(at);
                at += action == "Up" ? -1 : 1;
                kits.Insert(at, kit);
                break;
            case "Clone" when row.CanAdd: kits.Insert(++at, kit.DeepClone()); break;
            case "Remove" when row.CanRemove: kits.RemoveAt(at); break;
            default: return;
        }
        Commit(at);
    });

    sealed class Row(GunGameEditor editor, JsonNode kit, int index, int count)
    {
        public int Number => index + 1;
        public bool CanMoveUp => index > 0;
        public bool CanMoveDown => index < count - 1;
        public bool CanAdd => count < GunGame.MaxStages;
        public bool CanRemove => count > 1;
        public bool IsCurrent => index < editor.Stages.Items.Count && editor.Stages.Items[index] == this;
        public string WeaponLabel => $"Stage {Number} weapon";
        public string EquipmentLabel => $"Stage {Number} equipment";
        public string[] Weapons { get; } = Choices(GunGame.WeaponNames, GunGame.Name(kit, false));
        public string[] Items { get; } = Choices(["None", .. GunGame.EquipmentNames], GunGame.Name(kit, true));
        static string[] Choices(string[] names, string current) => names.Contains(current) ? names : [current, .. names];
        public string Weapon { get => GunGame.Name(kit, false); set => Edit(value, false); }
        public string Equipment { get => GunGame.Name(kit, true); set => Edit(value, true); }
        void Edit(string? name, bool equipment)
        {
            // Search filtering temporarily clears the selection. Preserve unknown grants.
            if (!IsCurrent || name == null || name == GunGame.Name(kit, equipment)) return;
            editor.run(() =>
            {
                GunGame.SetItem(kit, name, equipment);
                GunGame.Save(editor.mode, editor.phase.Id, editor.kits);
                editor.Stages.SelectedIndex = index;
                editor.changed();
                if ((equipment ? Items : Weapons)[0].StartsWith("Unknown (", StringComparison.Ordinal))
                    editor.Refresh(index);
            });
        }
    }
}
