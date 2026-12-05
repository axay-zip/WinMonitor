using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MonitorHub.Core.Persistence;

namespace MonitorHub_App;

public sealed partial class DashboardsPage : Page
{
    public DashboardsPage() => InitializeComponent();
    private async void OnLoaded(object sender, RoutedEventArgs e) => await LoadAsync();
    private async void OnWidgetToggled(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleSwitch toggle && toggle.Tag is string id)
        {
            try { await App.DashboardLayoutStore.SetEnabledAsync(id, toggle.IsOn); DashboardStatus.Text = "Dashboard layout saved."; }
            catch (Exception ex) { DashboardStatus.Text = $"Could not save layout ({ex.GetType().Name})."; }
        }
    }
    private async Task LoadAsync()
    {
        try { WidgetList.ItemsSource = await App.DashboardLayoutStore.ListAsync(); }
        catch (Exception ex) { DashboardStatus.Text = $"Could not load layout ({ex.GetType().Name})."; }
    }
}
