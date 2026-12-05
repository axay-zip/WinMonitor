using Microsoft.UI.Xaml.Controls;
using MonitorHub_App.ViewModels;

namespace MonitorHub_App;

public sealed partial class SettingsPage : Page
{
    public SettingsViewModel ViewModel { get; }

    public SettingsPage()
    {
        ViewModel = new SettingsViewModel(App.ThemePreferencesStore, App.ThemePreferences, App.ApplyTheme);
        InitializeComponent();
    }
}
