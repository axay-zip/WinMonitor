using System.IO.Pipes;
using System.Text.Json;
using MonitorHub.Core.Monitoring;
using MonitorHub.Core.Persistence;

namespace MonitorHub_App;

/// <summary>Calls a small read-only command set over the ACL-protected local service pipe.</summary>
internal static class EngineIpcClient
{
    private const string PipeName = "MonitorHub.Engine.v1";
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static Task<IReadOnlyList<Metric>?> GetLatestAsync(CancellationToken token = default) =>
        SendAsync<IReadOnlyList<Metric>>(new { command = "latest" }, token);

    public static Task<IReadOnlyList<string>?> GetMetricNamesAsync(CancellationToken token = default) =>
        SendAsync<IReadOnlyList<string>>(new { command = "metrics" }, token);

    public static Task<IReadOnlyList<AlertRule>?> GetAlertRulesAsync(CancellationToken token = default) =>
        SendAsync<IReadOnlyList<AlertRule>>(new { command = "list-rules" }, token);

    public static Task<IReadOnlyList<AlertEventRecord>?> GetAlertEventsAsync(CancellationToken token = default) =>
        SendAsync<IReadOnlyList<AlertEventRecord>>(new { command = "events" }, token);

    public static async Task<bool> SaveAlertRuleAsync(AlertRule rule, CancellationToken token = default) =>
        await SendAsync<SaveStatus>(new { command = "save-rule", rule }, token) is { Status: "saved" };

    public static async Task<bool> AcknowledgeAlertAsync(string id, CancellationToken token = default) =>
        await SendAsync<SaveStatus>(new { command = "acknowledge", id }, token) is { Status: "acknowledged" };

    public static Task<IReadOnlyList<Metric>?> GetHistoryAsync(string metric, DateTimeOffset since, CancellationToken token = default) =>
        SendAsync<IReadOnlyList<Metric>>(new { command = "history", metric, since = since.ToUniversalTime().ToString("O") }, token);

    public static async Task<bool> SetRetentionDaysAsync(int days, CancellationToken token = default) =>
        await SendAsync<SaveStatus>(new { command = "set-retention", days }, token) is { Status: "saved" };

    public static async Task<bool> IsRunningAsync(CancellationToken token = default) =>
        await SendAsync<EngineStatus>(new { command = "status" }, token) is { Status: "running" };

    private static async Task<T?> SendAsync<T>(object request, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            await using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(1200, timeout.Token);
            using var reader = new StreamReader(pipe, leaveOpen: true);
            await using var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
            await writer.WriteLineAsync(JsonSerializer.Serialize(request));
            var response = await reader.ReadLineAsync(timeout.Token);
            if (response is null || response.Length > 1_000_000 || response.Contains("\"error\"", StringComparison.Ordinal)) return default;
            return JsonSerializer.Deserialize<T>(response, JsonOptions);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return default; }
        // ConnectAsync throws TimeoutException when the engine service is not installed or not running.
        catch (TimeoutException) { return default; }
        catch (IOException) { return default; }
        catch (UnauthorizedAccessException) { return default; }
    }

    private sealed record EngineStatus(string Status, string Service);
    private sealed record SaveStatus(string Status, int Days);
}
