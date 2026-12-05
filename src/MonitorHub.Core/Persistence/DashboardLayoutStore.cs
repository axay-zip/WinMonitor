using Microsoft.Data.Sqlite;

namespace MonitorHub.Core.Persistence;

public sealed record DashboardWidget(string Id, string Kind, string Title, int Position, bool Enabled);

public sealed class DashboardLayoutStore(string connectionString)
{
    private static readonly DashboardWidget[] Defaults =
    [
        new("cpu", "metric", "CPU utilization", 0, true),
        new("memory", "metric", "Memory utilization", 1, true),
        new("temperatures", "group", "Hardware temperatures", 2, true),
        new("cpu-history", "chart", "CPU history", 3, true),
        new("storage", "group", "Storage utilization", 4, true),
        new("alerts", "list", "Active alerts", 5, true)
    ];

    public async Task<IReadOnlyList<DashboardWidget>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(connectionString); await connection.OpenAsync(cancellationToken);
        foreach (var item in Defaults)
        {
            var seed = connection.CreateCommand(); seed.CommandText = "INSERT OR IGNORE INTO DashboardWidgets(Id,Kind,Title,Position,Enabled) VALUES($id,$kind,$title,$position,1)"; seed.Parameters.AddWithValue("$id", item.Id); seed.Parameters.AddWithValue("$kind", item.Kind); seed.Parameters.AddWithValue("$title", item.Title); seed.Parameters.AddWithValue("$position", item.Position); await seed.ExecuteNonQueryAsync(cancellationToken);
        }
        var command = connection.CreateCommand(); command.CommandText = "SELECT Id,Kind,Title,Position,Enabled FROM DashboardWidgets ORDER BY Position";
        var result = new List<DashboardWidget>(); await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) result.Add(new DashboardWidget(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetInt32(3), reader.GetInt32(4) != 0));
        return result;
    }

    public async Task SetEnabledAsync(string id, bool enabled, CancellationToken cancellationToken = default)
    {
        if (!Defaults.Any(item => item.Id == id)) throw new ArgumentOutOfRangeException(nameof(id));
        await using var connection = new SqliteConnection(connectionString); await connection.OpenAsync(cancellationToken);
        var command = connection.CreateCommand(); command.CommandText = "UPDATE DashboardWidgets SET Enabled=$enabled WHERE Id=$id"; command.Parameters.AddWithValue("$enabled", enabled ? 1 : 0); command.Parameters.AddWithValue("$id", id); await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
