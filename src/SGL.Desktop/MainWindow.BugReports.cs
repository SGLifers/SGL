using System.Windows;
using SGL.Core;

namespace SGL.Desktop;

public partial class MainWindow
{
    Exception? lastReportError;
    void CrashReportPreference(object sender, RoutedEventArgs e)
    {
        if ((Application.Current as App)?.Diagnostics is not {} diagnostics) return;
        try { diagnostics.SetEnabled(SendCrashReports.IsChecked == true); }
        catch (Exception error)
        {
            SendCrashReports.IsChecked = diagnostics.Enabled;
            Status.Text = "Could not update crash reporting: " + error.Message;
        }
    }
    void ReportBug(object sender, RoutedEventArgs e) => Run(() =>
    {
        string diagnostics = BugReports.Diagnostics(typeof(MainWindow).Assembly.GetName().Version!,
            snapshot?.Modes.Count, snapshot?.Maps.Count, dirty, invalid.Count, lastReportError);
        new BugReportWindow(diagnostics) { Owner = this }.ShowDialog();
    });
}
