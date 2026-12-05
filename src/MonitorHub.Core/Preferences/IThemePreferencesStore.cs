namespace MonitorHub.Core.Preferences;

public interface IThemePreferencesStore
{
    ThemePreferences Load();
    void Save(ThemePreferences preferences);
}
