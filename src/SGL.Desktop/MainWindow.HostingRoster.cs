using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using SGL.Core;

namespace SGL.Desktop;

public partial class MainWindow
{
    HostPlayerRow[] hostRosterRows=[];
    HostPlayerRow? hostSelectedPlayer;
    readonly List<DataGrid> hostRosterTables=[];
    void RenderHostSelection()
    {
        PlayerActions.Visibility = hostSelectedPlayer == null ? Visibility.Collapsed : Visibility.Visible;
        HostPlayerSelection.Text = hostSelectedPlayer is {} p ? p.Name + " · " + p.TeamName
            : hostRosterRows.Length == 0 ? "Waiting for players" : "Select a player to manage their team or access.";
    }
    void RenderHostRoster(HostControlState state)
    {
        HostTeamTables.Children.Clear();hostRosterTables.Clear();
        foreach(var section in HostingRoster.Sections(state))
        {
            var ids=section.Players.Select(p=>p.Id).ToHashSet(StringComparer.Ordinal);
            var rows=hostRosterRows.Where(p=>ids.Contains(p.Player.Id)).ToArray();
            var grid=new DataGrid {AutoGenerateColumns=false,IsReadOnly=true,CanUserAddRows=false,CanUserDeleteRows=false,
                SelectionMode=DataGridSelectionMode.Single,SelectionUnit=DataGridSelectionUnit.FullRow,
                MinHeight=60,MaxHeight=260,RowHeight=30,FontSize=14,HeadersVisibility=DataGridHeadersVisibility.Column,
                GridLinesVisibility=DataGridGridLinesVisibility.None,Background=Brush("#171A32"),RowBackground=Brush("#171A32"),
                AlternatingRowBackground=Brush("#1D213B"),Foreground=Brushes.White,BorderBrush=Brush("#393653"),ItemsSource=rows};
            AutomationProperties.SetName(grid,section.Name+" players");
            var textStyle=new Style(typeof(TextBlock));textStyle.Setters.Add(new Setter(MarginProperty,new Thickness(8,0,8,0)));textStyle.Setters.Add(new Setter(VerticalAlignmentProperty,VerticalAlignment.Center));
            grid.Columns.Add(new DataGridTextColumn {Header="Player",Binding=new Binding("Name"),ElementStyle=textStyle,Width=new DataGridLength(1,DataGridLengthUnitType.Star)});
            grid.Columns.Add(new DataGridTextColumn {Header="Type",Binding=new Binding("Kind"),ElementStyle=textStyle,Width=80});
            grid.SelectedItem=rows.FirstOrDefault(p=>p==hostSelectedPlayer);
            grid.SelectionChanged+=HostPlayerSelected;
            var panel=new StackPanel();
            panel.Children.Add(new TextBlock {Text=section.Name+" ("+rows.Length+")",FontSize=16,Foreground=Brushes.White,Margin=new Thickness(0,0,0,8)});
            panel.Children.Add(grid);
            HostTeamTables.Children.Add(new Border {Child=panel,Margin=new Thickness(0,0,12,12)});
            hostRosterTables.Add(grid);
        }
        ResizeHostRoster();RenderHostSelection();
    }
    void HostRosterSizeChanged(object sender,SizeChangedEventArgs e)=>ResizeHostRoster();
    void ResizeHostRoster()
    {
        if(HostTeamTables==null)return;
        double available=HostTeamTables.ActualWidth;
        if(available<1)return;
        double width=Math.Max(1,(available>=820?available/2:available)-12);
        foreach(Border card in HostTeamTables.Children)card.Width=width;
    }
}
