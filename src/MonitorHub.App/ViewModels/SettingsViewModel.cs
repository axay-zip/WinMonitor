using CommunityToolkit.Mvvm.ComponentModel;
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
                _applyTheme(value);
            }
            catch (Exception)
            {
                App.WriteDiagnostic("Dark theme preference could not be saved/applied.");
                _isDarkThemeEnabled = !value;
                OnPropertyChanged(nameof(IsDarkThemeEnabled));
                ErrorMessage = "MonitorHub could not apply this appearance. The previous theme remains active.";
                return;
            }

            try
            {
                _store.Save(new ThemePreferences(value));
                ErrorMessage = string.Empty;
            }
            catch (Exception)
            {
                App.WriteDiagnostic("Dark theme was applied but could not be persisted.");
                ErrorMessage = "Theme changed for this session, but MonitorHub could not save the preference.";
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
