using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Data.Sqlite;
using MonitorHub.Core.Preferences;

namespace MonitorHub_App.ViewModels;

public sealed class SettingsViewModel : ObservableObject
{
    private readonly IThemePreferencesStore _store;
    private readonly Action<bool> _applyTheme;
    private bool _isDarkThemeEnabled;
    private string _errorMessage = string.Empty;

    public string ErrorMessage
    {
        get => _errorMessage;
        private set => SetProperty(ref _errorMessage, value);
    }

    public bool IsDarkThemeEnabled
    {
        get => _isDarkThemeEnabled;
        set
        {
            if (!SetProperty(ref _isDarkThemeEnabled, value)) return;
            try
            {
                _store.Save(new ThemePreferences(value));
                _applyTheme(value);
                ErrorMessage = string.Empty;
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
            {
                _isDarkThemeEnabled = !value;
                OnPropertyChanged(nameof(IsDarkThemeEnabled));
                ErrorMessage = "MonitorHub could not save this preference. Check access to your local app data folder and try again.";
            }
        }
    }

    public SettingsViewModel(IThemePreferencesStore store, ThemePreferences preferences, Action<bool> applyTheme)
    {
        _store = store;
        _applyTheme = applyTheme;
        _isDarkThemeEnabled = preferences.IsDarkThemeEnabled;
    }
}
