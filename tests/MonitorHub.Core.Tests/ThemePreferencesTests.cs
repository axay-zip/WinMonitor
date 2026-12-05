using MonitorHub.Core.Preferences;

namespace MonitorHub.Core.Tests;

public sealed class ThemePreferencesTests
{
    [Fact]
    public void DefaultPreference_UsesLightTheme()
    {
        var preferences = new ThemePreferences();

        Assert.False(preferences.IsDarkThemeEnabled);
    }

    [Fact]
    public void PreferenceRecord_StoresExplicitDarkThemeChoice()
    {
        var preferences = new ThemePreferences(IsDarkThemeEnabled: true);

        Assert.True(preferences.IsDarkThemeEnabled);
    }
}
