using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SGL.Core;

namespace SGL.Desktop;

public partial class BaseModeWindow : Window
{
    readonly JsonObject? source;
    readonly BaseMode[] choices;
    public BaseMode? SelectedBase => Choices.SelectedItem as BaseMode;
    public BaseModeChange? Change { get; private set; }

    public BaseModeWindow(JsonObject? mode = null)
    {
        InitializeComponent();
        source = mode;
        var current = source == null ? null : BaseModeChange.Identify(source);
        choices = BaseModes.All.Where(b => b != current).ToArray();
        Choices.ItemsSource = choices;
        if (source != null)
        {
            Title = Heading.Text = "Change base mode";
            Width = 880;
            MinWidth = 710;
            Apply.Content = "Change base";
            Current.Text = $"{Configuration.Name(source)}  ·  {current?.Name}";
            PreviewColumn.Width = new GridLength(1.35, GridUnitType.Star);
            Current.Visibility = PreviewPanel.Visibility = Visibility.Visible;
            RefreshPreview();
        }
        Loaded += (_,_) => Search.Focus();
    }
    void SearchChanged(object sender, TextChangedEventArgs e)
    {
        var words = Search.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        Choices.ItemsSource = choices.Where(b => words.All(word => b.Name.Contains(word, StringComparison.OrdinalIgnoreCase))).ToArray();
        Empty.Visibility = Choices.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    void SearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Down or Key.Enter) || Choices.Items.Count == 0) return;
        e.Handled = true;
        Choices.SelectedIndex = 0;
        Choices.UpdateLayout();
        (Choices.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem)?.Focus();
    }
    void Selected(object sender, SelectionChangedEventArgs e) => RefreshPreview();
    void RefreshPreview()
    {
        Change = null;
        Apply.IsEnabled = false;
        Details.Visibility = Visibility.Collapsed;
        PreviewHeading.Text = "Change preview";
        Summary.Text = "Choose a new base to review changes.";
        if (SelectedBase == null) return;
        if (source != null)
        {
            try { Change = BaseModeChange.Preview(source, SelectedBase.Id); }
            catch (Exception error) when (error is InvalidOperationException or System.IO.InvalidDataException or FormatException)
            {
                Summary.Text = error.Message;
                return;
            }
            PreviewHeading.Text = SelectedBase.Name;
            Summary.Text = "Your mode keeps its name and the edits listed below. Settings outside the editor use the new defaults. Save to game applies the change.";
            string[] Lines(bool edited, bool kept) => Change.Changes.Where(c => c.Edited == edited && c.Kept == kept).Select(c => c.Description).ToArray();
            var resets = Lines(true, false);
            var kept = Lines(true, true);
            var defaults = Lines(false, false);
            ResetHeading.Text = $"Edits that reset ({resets.Length})";
            Resets.Text = resets.Length == 0 ? "None" : string.Join("\n", resets);
            KeepHeading.Text = $"Edits kept ({kept.Length})";
            Kept.Text = kept.Length == 0 ? "None" : string.Join("\n", kept);
            DefaultSection.Header = $"Changed base defaults ({defaults.Length})";
            DefaultSection.Visibility = defaults.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            Defaults.Text = string.Join("\n", defaults);
            Details.Visibility = Visibility.Visible;
            Details.ScrollToTop();
        }
        Apply.IsEnabled = true;
    }
    void Confirm(object sender, RoutedEventArgs e)
    {
        if (SelectedBase != null && (source == null || Change?.Target == SelectedBase)) DialogResult = true;
    }
}
