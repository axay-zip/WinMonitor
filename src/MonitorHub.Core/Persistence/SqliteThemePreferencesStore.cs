using Microsoft.Data.Sqlite;
using MonitorHub.Core.Preferences;

namespace MonitorHub.Core.Persistence;

/// <summary>Persists user display preferences in the per-user MonitorHub database.</summary>
public sealed class SqliteThemePreferencesStore(string databasePath) : IThemePreferencesStore
{
    private readonly string _connectionString = CreateConnectionString(databasePath);

    public ThemePreferences Load()
    {
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM preferences WHERE key = 'dark_theme_enabled' LIMIT 1;";
        var value = command.ExecuteScalar();
        return new ThemePreferences(value is not null and not DBNull && value.ToString() == "1");
    }

    public void Save(ThemePreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        using var connection = OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO preferences(key, value) VALUES ('dark_theme_enabled', $value)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value;
            """;
        command.Parameters.AddWithValue("$value", preferences.IsDarkThemeEnabled ? "1" : "0");
        command.ExecuteNonQuery();
    }

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA busy_timeout=5000;
            CREATE TABLE IF NOT EXISTS preferences (
                key TEXT NOT NULL PRIMARY KEY,
                value TEXT NOT NULL
            );
            """;
        command.ExecuteNonQuery();
        return connection;
    }

    private static string CreateConnectionString(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        var fullPath = Path.GetFullPath(databasePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        return new SqliteConnectionStringBuilder
        {
            DataSource = fullPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = true,
            DefaultTimeout = 5
        }.ToString();
    }
}
