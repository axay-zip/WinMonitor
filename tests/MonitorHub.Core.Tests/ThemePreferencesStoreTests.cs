using MonitorHub.Core.Persistence;
using MonitorHub.Core.Preferences;
using Microsoft.Data.Sqlite;

namespace MonitorHub.Core.Tests;

public sealed class ThemePreferencesStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "MonitorHub.Tests", Guid.NewGuid().ToString("N"));
    private SqliteThemePreferencesStore CreateStore() => new(Path.Combine(_directory, "preferences.db"));

    [Fact]
    public void Load_WhenNoPreferenceExists_ReturnsLightThemeDefault()
    {
        var preferences = CreateStore().Load();

        Assert.False(preferences.IsDarkThemeEnabled);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Save_RoundTripsDarkThemeChoice(bool enabled)
    {
        var store = CreateStore();
        store.Save(new ThemePreferences(enabled));

        Assert.Equal(enabled, store.Load().IsDarkThemeEnabled);
    }

    [Fact]
    public void Save_UpdatesExistingPreference()
    {
        var store = CreateStore();
        store.Save(new ThemePreferences(true));
        store.Save(new ThemePreferences(false));

        Assert.False(store.Load().IsDarkThemeEnabled);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}
