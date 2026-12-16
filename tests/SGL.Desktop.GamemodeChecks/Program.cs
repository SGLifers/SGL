using System.IO;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;
using SGL.Core;
using SGL.Desktop;

static class GamemodeDesktopChecks
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    static object? Call(MainWindow w, string name, params object?[] args) => typeof(MainWindow).GetMethods(Flags).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(w, args);
    static T Control<T>(MainWindow w, string name) => (T)w.FindName(name);
    static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    static IEnumerable<DependencyObject> Children(DependencyObject parent)
    {
        if (parent is Panel panel) foreach (UIElement child in panel.Children) { yield return child; foreach (var nested in Children(child)) yield return nested; }
        else if (parent is Decorator decorator && decorator.Child != null) { yield return decorator.Child; foreach (var nested in Children(decorator.Child)) yield return nested; }
    }
    [STAThread]
    static void Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var resources = XDocument.Load("src/SGL.Desktop/App.xaml").Root!.Elements().Single();
        app.Resources = (ResourceDictionary)System.Windows.Markup.XamlReader.Parse(new XElement(XName.Get("ResourceDictionary", "http://schemas.microsoft.com/winfx/2006/xaml/presentation"), new XAttribute(XNamespace.Xmlns + "x", "http://schemas.microsoft.com/winfx/2006/xaml"), new XAttribute(XNamespace.Xmlns + "local", "clr-namespace:SGL.Desktop;assembly=SGL"), resources.Elements()).ToString());
        string temp = Path.Combine(Path.GetTempPath(), "sgl-mode-ui-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp); File.WriteAllText(Path.Combine(temp, "CloudSaveManifest.json"), "{\"Files\":[]}");
        var w = new MainWindow(["--data", Path.Combine(temp, "Data"), "--cloud-save", temp, "--no-update", "--no-mod-refresh"]);
        var tabs = Control<TabControl>(w, "Tabs");
        Check(ReferenceEquals(tabs.Items[0], Control<TabItem>(w, "HostingTab")), "Hosting is not the first navigation tab");
        var editorButtons = Children(Control<Grid>(w, "ModeEditor")).OfType<Button>().Select(b => b.Content as string).ToArray();
        Check(!editorButtons.Contains("Loadout") && !editorButtons.Contains("Export JSON"), "Removed editor buttons are still present");
        var rows = Control<StackPanel>(w, "Rows"); var categories = Control<ListBox>(w, "Categories"); var phases = Control<ComboBox>(w, "RulePhase");
        var search = Control<TextBox>(w, "SettingsSearch");
        var picker = new BaseModeWindow();
        var confirm = (Button)picker.FindName("Apply");
        var choices = (ListBox)picker.FindName("Choices");
        Check(!confirm.IsEnabled && choices.Items.Count == 88 && picker.SelectedBase == null, "New mode must require an explicit base");
        ((TextBox)picker.FindName("Search")).Text = "gun game";
        choices.SelectedValue = "gun-game";
        Check(confirm.IsEnabled && picker.SelectedBase?.Id == "gun-game", "Base search failed");
        ((TextBox)picker.FindName("Search")).Text = "no matching variant";
        Check(!confirm.IsEnabled && choices.Items.Count == 0, "Stale base remained actionable");
        picker.Close();

        var sample = Configuration.New("koth");
        sample["Options"]!["CustomName"] = "Friday night";
        var standard = Configuration.Rules(sample)[0].Id;
        Configuration.Set(sample, Configuration.Fields.Single(f=>(string?)f["id"]=="modePointsOnCapture"), "3", standard);
        Configuration.Set(sample, Configuration.Fields.Single(f=>(string?)f["id"]=="health"), "57", standard);
        Call(w,"Load",sample,"fixture-id");
        var changing = new BaseModeWindow(sample);
        var destinations = (ListBox)changing.FindName("Choices");
        Check(destinations.Items.Count==87 && !destinations.Items.Contains(BaseModes.Find("koth")), "Current base was offered as destination");
        ((TextBox)changing.FindName("Search")).Text = "team deathmatch";
        destinations.SelectedValue = "tdm";
        Check(changing.Change != null && ((TextBlock)changing.FindName("Kept")).Text.Contains("57")
            && ((TextBlock)changing.FindName("Resets")).Text.Contains("Points on Capture"), "Missing migration preview");
        Check(Control<TextBlock>(w,"BaseName").Text==BaseModes.Find("koth").Name,"Preview mutated the editor");
        var content = (FrameworkElement)changing.Content; changing.Content=null;
        var previewFrame = new Border { Child=content, Background=changing.Background };
        System.Windows.Documents.TextElement.SetForeground(previewFrame,Brushes.White);
        System.Windows.Documents.TextElement.SetFontSize(previewFrame,14);
        previewFrame.Measure(new Size(850,505)); previewFrame.Arrange(new Rect(0,0,850,505)); previewFrame.UpdateLayout();
        var previewImage = new RenderTargetBitmap(850,505,96,96,PixelFormats.Pbgra32); previewImage.Render(previewFrame);
        var pngPreview=new PngBitmapEncoder(); pngPreview.Frames.Add(BitmapFrame.Create(previewImage));
        Directory.CreateDirectory("artifacts");
        using(var file=File.Create("artifacts/base-change.png")) pngPreview.Save(file);
        Call(w,"ApplyBaseChange",changing.Change!);
        changing.Close();
        Check(Control<TextBlock>(w,"BaseName").Text==BaseModes.Find("tdm").Name && Control<TextBox>(w,"ModeName").Text=="Friday night"
            && (string?)typeof(MainWindow).GetField("selectedId", Flags)!.GetValue(w)=="fixture-id","Changing the base lost the saved identity");
        Check((bool)typeof(MainWindow).GetField("dirty", Flags)!.GetValue(w)!,"Base change should remain unsaved");
        Check(JsonNode.DeepEquals((JsonObject?)typeof(MainWindow).GetField("beforeBaseChange", Flags)!.GetValue(w),sample),"Reset lost the opened base");
        foreach (var basis in BaseModes.All)
        {
            var payload = Configuration.New(basis.Id); string before = Json.Canonical(payload);
            Call(w, "Load", payload, null);
            Check(phases.Items.Count == 2, "Missing rule selector: " + basis.Name);
            foreach (RuleContext phase in phases.Items.Cast<RuleContext>().ToArray())
            {
                phases.SelectedValue = phase.Id;
                foreach (string category in categories.Items)
                {
                    categories.SelectedItem = category; Call(w, "Render");
                    var controls = Children(rows).ToArray();
                    var expected = GamemodeUi.Fields(payload, phase).Where(f => (string?)f["ui"]?["category"] == category).ToArray();
                    foreach (var field in expected)
                    {
                        string id = (string)field["id"]!;
                        if ((string?)field["type"] != "boolean")
                            Check(controls.Any(c => AutomationProperties.GetAutomationId(c) == id), "Missing rendered field: " + basis.Name + "/" + phase.Name + "/" + id);
                        string label = (string?)field["ui"]?["label"] ?? (string)field["label"]!;
                        Check(controls.OfType<TextBlock>().Any(t => t.Text == label), "Missing field label");
                    }
                }
            }
            var edited = (JsonObject)typeof(MainWindow).GetField("payload", Flags)!.GetValue(w)!;
            Check(Json.Canonical(edited) == before, "Rendering clamped or changed the template: " + basis.Name);
        }
        Call(w, "Load", Configuration.New("koth"), null);
        search.Text = "time to capture";
        Check(Children(rows).OfType<TextBox>().Any(t => AutomationProperties.GetAutomationId(t) == "modeTimeToCapture"), "Objective search failed");
        Check(!Children(rows).OfType<TextBlock>().Any(t => t.Text.Contains("SGL extra")), "In-game KOTH capture control labeled extra");
        search.Text = "bot difficulty";
        Check(Children(rows).OfType<TextBlock>().Any(t => t.Text.Contains("SGL extra")), "Hidden bot difficulty missing extra marker");
        // Preserve an imported objective component, but make its non-native status explicit for TDM.
        search.Clear(); var tdm = Configuration.New("tdm"); var koth = Configuration.New("koth");
        var capture = Configuration.Fields.Single(f => (string?)f["id"] == "modePointsOnCapture");
        string captureOption = (string)capture["option"]!;
        tdm["Options"]!["OptionMap"]![Configuration.Rules(tdm)[0].Id]!["Options"]![captureOption] = koth["Options"]!["OptionMap"]![Configuration.Rules(koth)[0].Id]!["Options"]![captureOption]!.DeepClone();
        Call(w, "Load", tdm, null); search.Text = "points on capture";
        Check(Children(rows).OfType<TextBox>().Any(t => AutomationProperties.GetAutomationId(t) == "modePointsOnCapture"), "Imported objective control was hidden");
        Check(Children(rows).OfType<TextBlock>().Any(t => t.Text.Contains("SGL extra") && t.Text.Contains("not native to Team Deathmatch")), "Non-native TDM capture setting missing explicit base marker");
        search.Clear();
        Call(w, "Load", Configuration.New("swat"), null); search.Text = "precision damage multiplier";
        Check(Children(rows).OfType<TextBox>().Any(t => t.Text == "10000"), "Stored SWAT multiplier was clamped");
        Check(Children(rows).OfType<TextBlock>().Any(t => t.Text.Contains("Outside in-game range")), "Out-of-range marker missing");
        search.Clear(); Call(w, "Load", Configuration.New("firecracker"), null); search.Text = "bomb explode time";
        Check(Children(rows).OfType<TextBox>().Single(t => AutomationProperties.GetAutomationId(t) == "modeBombExplodeTime").Text == "50", "Wrong standard Firecracker value");
        phases.SelectedIndex = 1;
        Check(Children(rows).OfType<TextBox>().Single(t => AutomationProperties.GetAutomationId(t) == "modeBombExplodeTime").Text == "15", "Wrong tiebreaker Firecracker value");
        var input = Children(rows).OfType<TextBox>().Single(t => AutomationProperties.GetAutomationId(t) == "modeBombExplodeTime"); input.Text = "25";
        phases.SelectedIndex = 0;
        Check(Children(rows).OfType<TextBox>().Single(t => AutomationProperties.GetAutomationId(t) == "modeBombExplodeTime").Text == "50", "Editing tiebreaker changed standard phase");
        Check(!categories.Items.Contains("Gun Game"), "Progression visible on Firecracker");
        Call(w, "NewDocument", "gun-game");
        var editor = Control<GunGameEditor>(w, "Progression");
        var list = (ListBox)editor.FindName("Stages");
        Check((string)categories.SelectedItem == "Gun Game" && list.Items.Count == 25, "Gun Game startup");
        search.Text = "stage order";
        var link = Children(rows).OfType<Button>().Single();
        link.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(search.Text == "" && editor.Visibility == Visibility.Visible, "Gun Game search navigation");
        tabs.SelectedItem = Control<TabItem>(w, "ModesTab");
        var gun = (JsonObject)typeof(MainWindow).GetField("payload", Flags)!.GetValue(w)!;
        var rules = Configuration.Rules(gun);
        var root = (FrameworkElement)w.Content; w.Content = null;
        var frame = new Border { Child = root, Background = (Brush)new BrushConverter().ConvertFromString("#10152B")! };
        System.Windows.Documents.TextElement.SetForeground(frame, Brushes.White);
        System.Windows.Documents.TextElement.SetFontFamily(frame, new FontFamily("Segoe UI"));
        System.Windows.Documents.TextElement.SetFontSize(frame, 14);
        void Layout(int width, int height)
        {
            frame.Measure(new Size(width, height)); frame.Arrange(new Rect(0, 0, width, height));
            frame.UpdateLayout(); Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background); frame.UpdateLayout();
            Check(list.ActualWidth >= 380 && list.ActualHeight >= 60, $"Gun Game list clipped at {width} ({list.ActualWidth} x {list.ActualHeight})");
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(frame);
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
            Directory.CreateDirectory("artifacts");
            using var file = File.Create($"artifacts/gun-game-{width}.png"); png.Save(file);
        }
        static IEnumerable<DependencyObject> Visuals(DependencyObject parent)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                yield return child;
                foreach (var nested in Visuals(child)) yield return nested;
            }
        }
        void Click(Button b) { b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); frame.UpdateLayout(); }
        DependencyObject Row(int i) => list.ItemContainerGenerator.ContainerFromIndex(i);
        void RowAction(int i, string tag) => Click(Visuals(Row(i)).OfType<Button>().Single(b => (string?)b.Tag == tag));
        Layout(1350, 900);
        var picks = Visuals(Row(0)).OfType<ComboBox>().ToArray();
        Check(picks[0].Items.Count == 36 && picks[1].Items.Count == 6, "Missing stage choices");
        Check(JsonNode.DeepEquals(GunGame.Read(gun, rules[0].Id), GunGame.Default()), "Rendering stage controls mutated grants");
        picks[0].SelectedItem = "Cadence"; picks[1].SelectedItem = "Sticky Grenade";
        RowAction(0, "Clone");
        Check(list.Items.Count == 26 && GunGame.Limit(gun, rules[0].Id) == 26, "Duplicate did not update score");
        RowAction(1, "Down");
        RowAction(0, "Remove");
        var moved = GunGame.Read(gun, rules[0].Id);
        Check(GunGame.Name(moved[1]!, false) == "Cadence" && GunGame.Name(moved[1]!, true) == "Sticky Grenade", "Stage edit, duplicate or move lost equipment");
        Check(JsonNode.DeepEquals(GunGame.Read(gun, rules[1].Id), GunGame.Default()), "Tiebreaker changed");
        editor.Open(gun, rules[0], () => { }, action => action(), _ => true);
        Click((Button)editor.FindName("All")); Click((Button)editor.FindName("Copy"));
        Check(list.Items.Count == 36 && GunGame.Limit(gun, rules[1].Id) == 36, "Preset and copy");
        Click((Button)editor.FindName("Shuffle"));
        Check(GunGame.Read(gun, rules[0].Id).Select(k => GunGame.Name(k!, false)).Order().SequenceEqual(GunGame.WeaponNames), "Shuffle changed stage membership");
        Click((Button)editor.FindName("Stock")); Click((Button)editor.FindName("Add"));
        Check(list.Items.Count == 26, "Default and append");
        Layout(1000, 700);
        Check(list.SelectedIndex == 25, "Append did not select the new stage");
        phases.SelectedIndex = 1;
        Check(list.Items.Count == 36, "Phase switch lost copied stages");
        search.Text = "All guns";
        Call(w, "Load", Configuration.New("koth"), null);
        Check(editor.Visibility == Visibility.Collapsed && !categories.Items.Contains("Gun Game") && search.Text == "", "Progression leaked across modes");
        typeof(MainWindow).GetField("dirty", Flags)!.SetValue(w, false);
        Console.WriteLine("Passed desktop gamemode checks: all 88 presets, both phases, search, markers, stage editing and narrow layout. Temporary fixtures only.");
        app.Shutdown();
    }
}
