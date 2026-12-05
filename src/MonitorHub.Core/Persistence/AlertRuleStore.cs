using Microsoft.Data.Sqlite;
using MonitorHub.Core.Monitoring;

namespace MonitorHub.Core.Persistence;

public sealed record AlertEventRecord(string Id, string RuleId, string MetricName, string Severity, string Message,
    DateTimeOffset StartedUtc, DateTimeOffset? RecoveredUtc, DateTimeOffset? AcknowledgedUtc);

public sealed class AlertRuleStore(string connectionString)
{
    public async Task<IReadOnlyList<AlertRule>> ListRulesAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(connectionString); await connection.OpenAsync(cancellationToken);
        var command = connection.CreateCommand(); command.CommandText = "SELECT Id,Name,MetricName,Operator,Threshold,Severity,Enabled,CooldownSeconds,Hysteresis FROM AlertRules ORDER BY Name";
        var items = new List<AlertRule>(); await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) items.Add(new AlertRule(reader.GetString(0), reader.GetString(1), reader.GetString(2), Enum.Parse<AlertOperator>(reader.GetString(3)), reader.GetDouble(4), Enum.Parse<AlertSeverity>(reader.GetString(5)), TimeSpan.FromSeconds(reader.GetInt32(7)), reader.GetDouble(8), reader.GetInt32(6) != 0));
        return items;
    }

    public async Task SaveRuleAsync(AlertRule rule, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(rule.Name) || string.IsNullOrWhiteSpace(rule.MetricName) || !double.IsFinite(rule.Threshold) || rule.Cooldown < TimeSpan.Zero || !double.IsFinite(rule.Hysteresis) || rule.Hysteresis < 0) throw new ArgumentException("Alert rule values are invalid.", nameof(rule));
        await using var connection = new SqliteConnection(connectionString); await connection.OpenAsync(cancellationToken);
        var command = connection.CreateCommand(); command.CommandText = "INSERT INTO AlertRules(Id,Name,MetricName,Operator,Threshold,Severity,Enabled,CooldownSeconds,Hysteresis) VALUES($id,$name,$metric,$operator,$threshold,$severity,$enabled,$cooldown,$hysteresis) ON CONFLICT(Id) DO UPDATE SET Name=excluded.Name,MetricName=excluded.MetricName,Operator=excluded.Operator,Threshold=excluded.Threshold,Severity=excluded.Severity,Enabled=excluded.Enabled,CooldownSeconds=excluded.CooldownSeconds,Hysteresis=excluded.Hysteresis";
        command.Parameters.AddWithValue("$id", rule.Id); command.Parameters.AddWithValue("$name", rule.Name); command.Parameters.AddWithValue("$metric", rule.MetricName); command.Parameters.AddWithValue("$operator", rule.Operator.ToString()); command.Parameters.AddWithValue("$threshold", rule.Threshold); command.Parameters.AddWithValue("$severity", rule.Severity.ToString()); command.Parameters.AddWithValue("$enabled", rule.Enabled ? 1 : 0); command.Parameters.AddWithValue("$cooldown", checked((int)rule.Cooldown.TotalSeconds)); command.Parameters.AddWithValue("$hysteresis", rule.Hysteresis);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task RecordTransitionAsync(AlertRule rule, AlertTransition transition, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(connectionString); await connection.OpenAsync(cancellationToken);
        var command = connection.CreateCommand();
        command.CommandText = transition.IsActive
            ? "INSERT INTO AlertEvents(Id,RuleId,MetricName,Severity,Message,StartedUtc) VALUES($id,$rule,$metric,$severity,$message,$time)"
            : "UPDATE AlertEvents SET RecoveredUtc=$time,Message=$message WHERE RuleId=$rule AND RecoveredUtc IS NULL";
        command.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("N")); command.Parameters.AddWithValue("$rule", rule.Id); command.Parameters.AddWithValue("$metric", rule.MetricName); command.Parameters.AddWithValue("$severity", transition.Severity.ToString()); command.Parameters.AddWithValue("$message", transition.Message); command.Parameters.AddWithValue("$time", transition.Timestamp.UtcDateTime.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AlertEventRecord>> ListEventsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(connectionString); await connection.OpenAsync(cancellationToken);
        var command = connection.CreateCommand(); command.CommandText = "SELECT Id,RuleId,MetricName,Severity,Message,StartedUtc,RecoveredUtc,AcknowledgedUtc FROM AlertEvents ORDER BY StartedUtc DESC LIMIT 200";
        var events = new List<AlertEventRecord>(); await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) events.Add(new AlertEventRecord(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4), DateTimeOffset.Parse(reader.GetString(5)), reader.IsDBNull(6) ? null : DateTimeOffset.Parse(reader.GetString(6)), reader.IsDBNull(7) ? null : DateTimeOffset.Parse(reader.GetString(7))));
        return events;
    }

    public async Task AcknowledgeAsync(string eventId, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(connectionString); await connection.OpenAsync(cancellationToken);
        var command = connection.CreateCommand(); command.CommandText = "UPDATE AlertEvents SET AcknowledgedUtc=$time WHERE Id=$id"; command.Parameters.AddWithValue("$time", now.UtcDateTime.ToString("O")); command.Parameters.AddWithValue("$id", eventId); await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
