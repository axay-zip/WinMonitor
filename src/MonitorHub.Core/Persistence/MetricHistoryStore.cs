using Microsoft.Data.Sqlite;
using MonitorHub.Core.Monitoring;

namespace MonitorHub.Core.Persistence;

public sealed class MetricHistoryStore(string connectionString)
{
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS MetricHistory (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                DeviceId TEXT NOT NULL,
                Name TEXT NOT NULL,
                Category TEXT NOT NULL,
                Value REAL NULL,
                Unit TEXT NOT NULL,
                Status INTEGER NOT NULL,
                TimestampUtc TEXT NOT NULL,
                Source TEXT NOT NULL,
                Detail TEXT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_MetricHistory_DeviceMetricTime
              ON MetricHistory(DeviceId, Name, TimestampUtc);
            PRAGMA journal_mode=WAL;
            PRAGMA busy_timeout=5000;
            CREATE TABLE IF NOT EXISTS AlertRules (
                Id TEXT PRIMARY KEY,
                Name TEXT NOT NULL,
                MetricName TEXT NOT NULL,
                Operator TEXT NOT NULL,
                Threshold REAL NOT NULL,
                Severity TEXT NOT NULL,
                Enabled INTEGER NOT NULL,
                CooldownSeconds INTEGER NOT NULL DEFAULT 300,
                Hysteresis REAL NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS AlertEvents (
                Id TEXT PRIMARY KEY,
                RuleId TEXT NOT NULL,
                MetricName TEXT NOT NULL,
                Severity TEXT NOT NULL,
                Message TEXT NOT NULL,
                StartedUtc TEXT NOT NULL,
                RecoveredUtc TEXT NULL,
                AcknowledgedUtc TEXT NULL
            );
            CREATE TABLE IF NOT EXISTS DashboardWidgets (
                Id TEXT PRIMARY KEY,
                Kind TEXT NOT NULL,
                Title TEXT NOT NULL,
                Position INTEGER NOT NULL,
                Enabled INTEGER NOT NULL DEFAULT 1
            );
            CREATE TABLE IF NOT EXISTS SnmpDevices (
                Id TEXT PRIMARY KEY,
                Host TEXT NOT NULL,
                Port INTEGER NOT NULL,
                Protocol TEXT NOT NULL,
                ProtectedProfile BLOB NOT NULL,
                AddedUtc TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS MonitoringSettings (
                Key TEXT NOT NULL PRIMARY KEY,
                Value TEXT NOT NULL
            );
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task AddAsync(IEnumerable<Metric> metrics, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        foreach (var metric in metrics)
        {
            var command = connection.CreateCommand();
            command.Transaction = (SqliteTransaction)transaction;
            command.CommandText = "INSERT INTO MetricHistory(DeviceId,Name,Category,Value,Unit,Status,TimestampUtc,Source,Detail) VALUES($device,$name,$category,$value,$unit,$status,$time,$source,$detail)";
            command.Parameters.AddWithValue("$device", metric.DeviceId);
            command.Parameters.AddWithValue("$name", metric.Name);
            command.Parameters.AddWithValue("$category", metric.Category);
            command.Parameters.AddWithValue("$value", (object?)metric.Value ?? DBNull.Value);
            command.Parameters.AddWithValue("$unit", metric.Unit);
            command.Parameters.AddWithValue("$status", (int)metric.Status);
            command.Parameters.AddWithValue("$time", metric.Timestamp.UtcDateTime.ToString("O"));
            command.Parameters.AddWithValue("$source", metric.Source);
            command.Parameters.AddWithValue("$detail", (object?)metric.Detail ?? DBNull.Value);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Metric>> ReadAsync(string deviceId, string metricName, DateTimeOffset since, CancellationToken cancellationToken = default, int limit = 2000)
    {
        if (limit is < 1 or > 10000) throw new ArgumentOutOfRangeException(nameof(limit));
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        var command = connection.CreateCommand();
        command.CommandText = "SELECT DeviceId,Name,Category,Value,Unit,Status,TimestampUtc,Source,Detail FROM MetricHistory WHERE DeviceId=$device AND Name=$name AND TimestampUtc >= $since ORDER BY TimestampUtc LIMIT $limit";
        command.Parameters.AddWithValue("$device", deviceId);
        command.Parameters.AddWithValue("$name", metricName);
        command.Parameters.AddWithValue("$since", since.UtcDateTime.ToString("O"));
        command.Parameters.AddWithValue("$limit", limit);
        var result = new List<Metric>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            result.Add(new Metric(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetDouble(3), reader.GetString(4), (MetricStatus)reader.GetInt32(5), DateTimeOffset.Parse(reader.GetString(6)), reader.GetString(7), reader.IsDBNull(8) ? null : reader.GetString(8)));
        return result;
    }

    public async Task<int> CleanupAsync(TimeSpan retention, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        if (retention <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(retention));
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM MetricHistory WHERE TimestampUtc < $cutoff";
        command.Parameters.AddWithValue("$cutoff", (now - retention).UtcDateTime.ToString("O"));
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<int> GetRetentionDaysAsync(int defaultValue = 30, CancellationToken cancellationToken = default)
    {
        ValidateRetentionDays(defaultValue);
        await using var connection = new SqliteConnection(connectionString); await connection.OpenAsync(cancellationToken);
        var command = connection.CreateCommand(); command.CommandText = "SELECT Value FROM MonitoringSettings WHERE Key='retention_days'";
        var value = await command.ExecuteScalarAsync(cancellationToken);
        return int.TryParse(value?.ToString(), out var days) && days is >= 1 and <= 365 ? days : defaultValue;
    }

    public async Task SetRetentionDaysAsync(int days, CancellationToken cancellationToken = default)
    {
        ValidateRetentionDays(days);
        await using var connection = new SqliteConnection(connectionString); await connection.OpenAsync(cancellationToken);
        var command = connection.CreateCommand(); command.CommandText = "INSERT INTO MonitoringSettings(Key,Value) VALUES('retention_days',$days) ON CONFLICT(Key) DO UPDATE SET Value=excluded.Value";
        command.Parameters.AddWithValue("$days", days.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static void ValidateRetentionDays(int days)
    {
        if (days is < 1 or > 365) throw new ArgumentOutOfRangeException(nameof(days), "Retention must be between 1 and 365 days.");
    }

    public async Task<IReadOnlyList<string>> ListMetricsAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(connectionString); await connection.OpenAsync(cancellationToken);
        var command = connection.CreateCommand(); command.CommandText = "SELECT DISTINCT Name FROM MetricHistory WHERE DeviceId=$device ORDER BY Name"; command.Parameters.AddWithValue("$device", deviceId);
        var names = new List<string>(); await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) names.Add(reader.GetString(0));
        return names;
    }

    public async Task<IReadOnlyList<string>> ListDevicesAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(connectionString); await connection.OpenAsync(cancellationToken);
        var command = connection.CreateCommand(); command.CommandText = "SELECT DISTINCT DeviceId FROM MetricHistory ORDER BY DeviceId";
        var devices = new List<string>(); await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) devices.Add(reader.GetString(0));
        return devices;
    }

    public async Task<IReadOnlyList<Metric>> ReadRecentAsync(string deviceId, int limit = 200, CancellationToken cancellationToken = default)
    {
        if (limit is < 1 or > 2000) throw new ArgumentOutOfRangeException(nameof(limit));
        await using var connection = new SqliteConnection(connectionString); await connection.OpenAsync(cancellationToken);
        var command = connection.CreateCommand(); command.CommandText = "SELECT DeviceId,Name,Category,Value,Unit,Status,TimestampUtc,Source,Detail FROM MetricHistory WHERE DeviceId=$device ORDER BY TimestampUtc DESC LIMIT $limit";
        command.Parameters.AddWithValue("$device", deviceId); command.Parameters.AddWithValue("$limit", limit);
        var result = new List<Metric>(); await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(new Metric(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetDouble(3), reader.GetString(4), (MetricStatus)reader.GetInt32(5), DateTimeOffset.Parse(reader.GetString(6)), reader.GetString(7), reader.IsDBNull(8) ? null : reader.GetString(8)));
        result.Reverse();
        return result;
    }
}
