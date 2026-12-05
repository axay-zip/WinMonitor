using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using MonitorHub.Core.Persistence;

namespace MonitorHub.Engine;

/// <summary>Local metrics and bounded retention settings pipe. ACL permits interactive local sessions and denies network logons.</summary>
public sealed class IpcServer(ILogger<IpcServer> logger, MetricHistoryStore history, AlertRuleStore alertStore) : BackgroundService
{
    public const string PipeName = "MonitorHub.Engine.v1";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var acl = new PipeSecurity();
                acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.InteractiveSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
                acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
                await using var pipe = NamedPipeServerStreamAcl.Create(PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous, 512, 512, acl, HandleInheritability.None, PipeAccessRights.ReadWrite);
                await pipe.WaitForConnectionAsync(stoppingToken);
                using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
                var line = await ReadBoundedLineAsync(pipe, 2048, stoppingToken);
                if (line is null) continue;
                using var request = JsonDocument.Parse(line);
                var command = request.RootElement.TryGetProperty("command", out var value) ? value.GetString() : null;
                object response = command switch
                {
                    "status" => new { status = "running", service = "MonitorHub.Engine" },
                    "latest" => await history.ReadRecentAsync(Environment.MachineName, 256, stoppingToken),
                    "metrics" => await history.ListMetricsAsync(Environment.MachineName, stoppingToken),
                    "history" => await ReadHistoryAsync(request.RootElement, stoppingToken),
                    "set-retention" => await SetRetentionAsync(request.RootElement, stoppingToken),
                    "list-rules" => await alertStore.ListRulesAsync(stoppingToken),
                    "save-rule" => await SaveRuleAsync(request.RootElement, stoppingToken),
                    "events" => await alertStore.ListEventsAsync(stoppingToken),
                    "acknowledge" => await AcknowledgeAsync(request.RootElement, stoppingToken),
                    _ => new { error = "unsupported_request" }
                };
                await writer.WriteLineAsync(JsonSerializer.Serialize(response));
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogWarning("Local IPC request failed ({ErrorType}).", ex.GetType().Name); await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken); }
        }
    }

    private async Task<object> SaveRuleAsync(JsonElement request, CancellationToken cancellationToken)
    {
        if (!request.TryGetProperty("rule", out var ruleElement)) return new { error = "invalid_rule" };
        var rule = ruleElement.Deserialize<MonitorHub.Core.Monitoring.AlertRule>();
        if (rule is null || string.IsNullOrWhiteSpace(rule.Id) || string.IsNullOrWhiteSpace(rule.Name) || string.IsNullOrWhiteSpace(rule.MetricName) || rule.Id.Length > 64 || rule.Name.Length > 128 || rule.MetricName.Length > 128) return new { error = "invalid_rule" };
        await alertStore.SaveRuleAsync(rule, cancellationToken);
        return new { status = "saved" };
    }

    private async Task<object> AcknowledgeAsync(JsonElement request, CancellationToken cancellationToken)
    {
        if (!request.TryGetProperty("id", out var idElement) || idElement.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(idElement.GetString()) || idElement.GetString()!.Length > 64)
            return new { error = "invalid_event_id" };
        await alertStore.AcknowledgeAsync(idElement.GetString()!, DateTimeOffset.UtcNow, cancellationToken);
        return new { status = "acknowledged" };
    }

    private async Task<object> SetRetentionAsync(JsonElement request, CancellationToken cancellationToken)
    {
        if (!request.TryGetProperty("days", out var daysElement) || !daysElement.TryGetInt32(out var days) || days is < 1 or > 365) return new { error = "retention_must_be_between_1_and_365_days" };
        await history.SetRetentionDaysAsync(days, cancellationToken);
        return new { status = "saved", days };
    }

    private async Task<object> ReadHistoryAsync(JsonElement request, CancellationToken cancellationToken)
    {
        if (!request.TryGetProperty("metric", out var metricElement) || metricElement.ValueKind != JsonValueKind.String) return new { error = "invalid_metric" };
        var metric = metricElement.GetString();
        if (string.IsNullOrWhiteSpace(metric) || metric.Length > 128) return new { error = "invalid_metric" };
        var since = DateTimeOffset.UtcNow.AddHours(-24);
        if (request.TryGetProperty("since", out var sinceElement) && sinceElement.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(sinceElement.GetString(), out var parsed))
            since = parsed < DateTimeOffset.UtcNow.AddDays(-30) ? DateTimeOffset.UtcNow.AddDays(-30) : parsed;
        return await history.ReadAsync(Environment.MachineName, metric, since, cancellationToken, 2000);
    }

    private static async Task<string?> ReadBoundedLineAsync(Stream stream, int maxBytes, CancellationToken cancellationToken)
    {
        var buffer = new byte[maxBytes];
        for (var count = 0; count < maxBytes; count++)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(count, 1), cancellationToken);
            if (read == 0) return count == 0 ? null : Encoding.UTF8.GetString(buffer, 0, count);
            if (buffer[count] == (byte)'\n') return Encoding.UTF8.GetString(buffer, 0, count).TrimEnd('\r');
        }
        return null;
    }
}
