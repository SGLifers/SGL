using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using SGL.Core;

namespace SGL.Desktop;

public sealed class HostingContentWindow : Window
{
    public sealed class Entry(string name,string detail,SavedMap? map=null)
    {
        public string Name {get;}=name;
        public string Detail {get;}=detail;
        public SavedMap? Map {get;}=map;
        public string Identity=>Map?.Id??"";
        public bool Chosen {get;set;}
    }
    readonly Entry[] modes,maps;
    readonly TextBox list;
    readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap,Margin=new(0,8,0,8)};
    public string[] SelectedModes=>modes.Where(e=>e.Chosen).Select(e=>e.Name).ToArray();
    public SavedMap[] SelectedMaps=>maps.Where(e=>e.Chosen).Select(e=>e.Map!).ToArray();
    public string MapList=>list.Text;
    public HostingContentWindow(HostingRotation rotation,GameSnapshot snapshot)
    {
        Title="SGL · Add custom content";Width=850;Height=650;MinWidth=650;MinHeight=500;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var installed=snapshot.Modes.Select(m=>m.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        modes=rotation.Gamemodes.Concat(installed).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase)
            .Select(n=>new Entry(n,installed.Contains(n)?"Installed gamemode":"In rotation")).ToArray();
        var duplicates=snapshot.Maps.GroupBy(m=>m.Name,StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        maps=snapshot.Maps.OrderBy(m=>m.Name,StringComparer.CurrentCultureIgnoreCase).ThenBy(m=>m.Id,StringComparer.Ordinal)
            .Select(m=>new Entry(m.Name,m.Author+(duplicates.Contains(m.Name)?" · "+m.Id[..Math.Min(12,m.Id.Length)]:""),m)).ToArray();
        var root=new Grid{Margin=new(20)};
        foreach(var height in new[]{GridLength.Auto,new GridLength(1,GridUnitType.Star),GridLength.Auto,GridLength.Auto,GridLength.Auto})root.RowDefinitions.Add(new(){Height=height});
        root.Children.Add(new TextBlock{Text="Choose gamemodes and installed maps, then link them through a map list.",TextWrapping=TextWrapping.Wrap,Margin=new(0,0,0,14)});
        var columns=new Grid();columns.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});columns.ColumnDefinitions.Add(new(){Width=new(16)});columns.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});
        var modePicker=Picker("Gamemodes",modes);var mapPicker=Picker("Installed custom maps",maps);columns.Children.Add(modePicker);Grid.SetColumn(mapPicker,2);columns.Children.Add(mapPicker);Grid.SetRow(columns,1);root.Children.Add(columns);
        var destination=new StackPanel{Margin=new(0,14,0,0)};destination.Children.Add(new TextBlock{Text="Map list · enter a name or select an existing list",Margin=new(0,0,0,5)});
        var destinationRow=new DockPanel();var existing=new ComboBox{ItemsSource=rotation.MapLists.Keys.ToArray(),Width=260,Margin=new(12,0,0,0),MaxDropDownHeight=220};DockPanel.SetDock(existing,Dock.Right);destinationRow.Children.Add(existing);
        list=new TextBox{Text="Custom maps",MaxLength=120};destinationRow.Children.Add(list);existing.SelectionChanged+=(_,_)=>{if(existing.SelectedItem is string name)list.Text=name;};
        System.Windows.Automation.AutomationProperties.SetName(existing,"Existing map lists");System.Windows.Automation.AutomationProperties.SetName(list,"Map list name");
        destination.Children.Add(destinationRow);Grid.SetRow(destination,2);root.Children.Add(destination);
        Grid.SetRow(status,3);root.Children.Add(status);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};var add=new Button{Content="Add to rotation",IsDefault=true};var cancel=new Button{Content="Cancel",IsCancel=true};buttons.Children.Add(add);buttons.Children.Add(cancel);Grid.SetRow(buttons,4);root.Children.Add(buttons);
        add.Click+=(_,_)=>{try{rotation.Copy().AddContent(SelectedModes,SelectedMaps,MapList);DialogResult=true;}catch(Exception error){status.Text=error.Message;}};
        Content=root;
    }
    static FrameworkElement Picker(string title,Entry[] entries)
    {
        var grid=new Grid();grid.RowDefinitions.Add(new(){Height=GridLength.Auto});grid.RowDefinitions.Add(new(){Height=GridLength.Auto});grid.RowDefinitions.Add(new(){Height=new(1,GridUnitType.Star)});
        grid.Children.Add(new TextBlock{Text=title,FontSize=18,Margin=new(0,0,0,8)});
        var search=new TextBox{ToolTip="Search "+title,Margin=new(0,0,0,8)};System.Windows.Automation.AutomationProperties.SetName(search,"Search "+title);Grid.SetRow(search,1);grid.Children.Add(search);
        var view=new ListCollectionView(entries);var items=new ItemsControl{ItemsSource=view};
        var checkbox=new FrameworkElementFactory(typeof(CheckBox));checkbox.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty,new Binding(nameof(Entry.Chosen)){Mode=BindingMode.TwoWay,UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged});checkbox.SetValue(MarginProperty,new Thickness(8));
        checkbox.SetBinding(System.Windows.Automation.AutomationProperties.NameProperty,new Binding(nameof(Entry.Name)));checkbox.SetBinding(ToolTipProperty,new Binding(nameof(Entry.Identity)));
        var labels=new FrameworkElementFactory(typeof(StackPanel));var name=new FrameworkElementFactory(typeof(TextBlock));name.SetBinding(TextBlock.TextProperty,new Binding(nameof(Entry.Name)));name.SetValue(TextBlock.TextWrappingProperty,TextWrapping.Wrap);labels.AppendChild(name);
        var detail=new FrameworkElementFactory(typeof(TextBlock));detail.SetBinding(TextBlock.TextProperty,new Binding(nameof(Entry.Detail)));detail.SetValue(TextBlock.FontSizeProperty,12d);detail.SetValue(TextBlock.ForegroundProperty,new SolidColorBrush(Color.FromRgb(185,183,214)));detail.SetValue(TextBlock.TextWrappingProperty,TextWrapping.Wrap);labels.AppendChild(detail);checkbox.AppendChild(labels);items.ItemTemplate=new DataTemplate{VisualTree=checkbox};
        var scroll=new ScrollViewer{Content=items,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};Grid.SetRow(scroll,2);grid.Children.Add(scroll);
        search.TextChanged+=(_,_)=>view.Filter=o=>o is Entry entry&&(entry.Name.Contains(search.Text,StringComparison.OrdinalIgnoreCase)||entry.Detail.Contains(search.Text,StringComparison.OrdinalIgnoreCase)||entry.Identity.Contains(search.Text,StringComparison.OrdinalIgnoreCase));
        return grid;
    }
}
