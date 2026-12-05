using Microsoft.UI.Xaml.Controls;
using MonitorHub_App.ViewModels;
using Microsoft.UI.Xaml;

namespace MonitorHub_App;

public sealed partial class SettingsPage : Page
{
    public SettingsViewModel ViewModel { get; }

    public SettingsPage()
    {
        ViewModel = new SettingsViewModel(App.ThemePreferencesStore, App.ThemePreferences, App.ApplyTheme);
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var days = await App.MetricHistoryStore.GetRetentionDaysAsync();
            RetentionDaysBox.Value = days;
            var synchronized = await EngineIpcClient.SetRetentionDaysAsync(days);
            RetentionStatus.Text = synchronized ? "Saved for local history and background engine." : "Saved for local history. Background engine will receive this setting when available.";
        }
        catch (Exception ex)
        {
            App.WriteDiagnostic($"Settings load failed: {ex.GetType().Name}");
            RetentionStatus.Text = "Settings could not be loaded. Existing theme preference remains available.";
        }
    }

    private async void OnSaveRetention(object sender, RoutedEventArgs e)
    {
        if (double.IsNaN(RetentionDaysBox.Value) || RetentionDaysBox.Value % 1 != 0 || RetentionDaysBox.Value is < 1 or > 365)
        { RetentionStatus.Text = "Choose a whole number from 1 to 365 days."; return; }
        var days = (int)RetentionDaysBox.Value;
        try
        {
            await App.MetricHistoryStore.SetRetentionDaysAsync(days);
            App.ServiceRetentionSynchronized = await EngineIpcClient.SetRetentionDaysAsync(days);
            RetentionStatus.Text = App.ServiceRetentionSynchronized ? "Retention saved for local history and background engine." : "Retention saved locally; the background engine will sync it when available.";
        }
        catch (Exception ex) { RetentionStatus.Text = $"Could not save retention ({ex.GetType().Name})."; }
    }
}
