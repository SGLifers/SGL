using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using static SGL.Core.HostingRotationEditor;

namespace SGL.Desktop;

public partial class HostingChoicePicker : UserControl
{
    sealed class Row(Choice item, Pool pool, Action changed) : INotifyPropertyChanged
    {
        public Choice Item => item;
        public string Description => string.Join(" · ", new[]{item.Name,item.Source,item.Detail,item.FileId}.Where(s => s.Length > 0));
        public bool Selected
        {
            get => item.Pools.Contains(pool);
            set
            {
                if (value == Selected) return;
                if (value) item.Pools.Add(pool); else item.Pools.Remove(pool);
                PropertyChanged?.Invoke(this, new(nameof(Selected)));
                changed();
            }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    readonly List<Choice> choices;
    Row[] rows = [];
    ListCollectionView? view;
    bool batch;
    internal event Action<Choice>? Highlighted;
    internal event Action? CountChanged;
    void Highlight(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Row row }) Highlighted?.Invoke(row.Item);
    }

    internal HostingChoicePicker(string title, List<Choice> choices, string[] sources)
    {
        InitializeComponent();
        this.choices = choices;
        Heading.Text = title == "Maps" ? "SELECT MAPS" : "SELECT MODES";
        Hint.Text = "Search " + title.ToLowerInvariant();
        AutomationProperties.SetName(Search, "Search " + title);
        AutomationProperties.SetName(Source, title + " source");
        Source.ItemsSource = new[]{"All sources"}.Concat(sources).Concat(choices.Any(c => c.Source == "Other") ? ["Other"] : Array.Empty<string>()).ToArray();
        Source.SelectedIndex = 0;
    }

    internal void ShowPool(Pool pool)
    {
        // Keep the current choices together when entering a list. Do not move a
        // row under the pointer when it is toggled.
        rows = choices.OrderByDescending(c => c.Pools.Contains(pool))
            .Select(c => new Row(c, pool, UpdateCount)).ToArray();
        view = new ListCollectionView(rows);
        Rows.ItemsSource = view;
        ApplyFilter();
    }

    void FilterChanged(object sender, RoutedEventArgs e) => ApplyFilter();
    void ApplyFilter()
    {
        if (view == null) return;
        var term = Search.Text.Trim();
        Hint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        view.Filter = obj => obj is Row row && (Source.SelectedIndex == 0 || row.Item.Source == (string)Source.SelectedItem)
            && (SelectedOnly.IsChecked != true || row.Selected)
            && (row.Description.Contains(term, StringComparison.CurrentCultureIgnoreCase) || row.Item.Key.Contains(term, StringComparison.OrdinalIgnoreCase));
        Scroll.ScrollToHome();
        UpdateCount();
    }

    void UpdateCount()
    {
        if (batch || view == null) return;
        if (SelectedOnly.IsChecked == true) view.Refresh();
        CountLabel.Text = $"{rows.Count(r => r.Selected)} selected · {view.Count} shown";
        Empty.Visibility = view.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        CountChanged?.Invoke();
    }

    void SelectShown(object sender, RoutedEventArgs e) => SetShown(true);
    void ClearShown(object sender, RoutedEventArgs e) => SetShown(false);
    void SetShown(bool selected)
    {
        if (view == null) return;
        batch = true;
        try { foreach (var row in view.Cast<Row>().ToArray()) row.Selected = selected; }
        finally { batch = false; UpdateCount(); }
    }
}
