using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace MonitorHub_App;

/// <summary>
/// The main content page displayed inside the application window.
/// </summary>
public sealed partial class MainPage : Page
{
    public MainPage()
    {
        InitializeComponent();
        ContentFrame.Navigate(typeof(OverviewPage));
    }

    private void OnItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer?.Tag is not string tag) return;
        try
        {
            if (tag == "overview") ContentFrame.Navigate(typeof(OverviewPage));
            else if (tag == "computer") ContentFrame.Navigate(typeof(MyComputerPage));
            else if (tag == "devices") ContentFrame.Navigate(typeof(SnmpDevicesPage));
            else if (tag == "network") ContentFrame.Navigate(typeof(NetworkPage));
            else if (tag == "integrations") ContentFrame.Navigate(typeof(IntegrationsPage));
            else if (tag == "smart-home") ContentFrame.Navigate(typeof(SmartHomePage));
            else if (tag == "history") ContentFrame.Navigate(typeof(HistoryPage));
            else if (tag == "alerts") ContentFrame.Navigate(typeof(AlertsPage));
            else if (tag == "dashboards") ContentFrame.Navigate(typeof(DashboardsPage));
            else if (tag == "settings") ContentFrame.Navigate(typeof(SettingsPage));
            else ContentFrame.Navigate(typeof(PlaceholderPage), args.InvokedItem?.ToString() ?? "Section");
        }
        catch (Exception ex)
        {
            App.WriteDiagnostic($"Navigation failed: {ex.GetType().Name}");
        }
    }
}
