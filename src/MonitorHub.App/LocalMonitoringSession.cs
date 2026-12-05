using MonitorHub.Core.Monitoring;
using MonitorHub.Core.Persistence;
using MonitorHub.WindowsProviders;

namespace MonitorHub_App;

/// <summary>Starts local collection at app launch so Overview works before visiting My Computer.</summary>
internal sealed class LocalMonitoringSession : IAsyncDisposable
{
    private readonly MetricHistoryStore history;
    private readonly AlertRuleStore alerts;
    private readonly LocalWindowsMetricProvider provider = new();
    private readonly CancellationTokenSource stop = new();
    private readonly Task loop;
    private readonly Dictionary<string, DateTimeOffset> lastSaved = new(StringComparer.Ordinal);
    private DateTimeOffset lastCleanup;

    public LocalMonitoringSession(MetricHistoryStore history, AlertRuleStore alerts)
    {
        this.history = history;
        this.alerts = alerts;
        loop = RunAsync(stop.Token);
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        try
        {
            do
            {
                try
                {
                    var service = await EngineIpcClient.GetLatestAsync(cancellationToken);
                    var metrics = service is { Count: > 0 }
                        ? service
                        : await Task.Run(async () => await provider.CollectAsync(cancellationToken), cancellationToken);

                    var newMetrics = metrics.Where(metric =>
                    {
                        var key = $"{metric.DeviceId}\0{metric.Name}";
                        if (lastSaved.TryGetValue(key, out var timestamp) && metric.Timestamp <= timestamp) return false;
                        lastSaved[key] = metric.Timestamp;
                        return true;
                    }).ToArray();
                    if (newMetrics.Length > 0)
                    {
                        await history.AddAsync(newMetrics, cancellationToken);
                        if (service is not { Count: > 0 })
                        {
                            var rules = await alerts.ListRulesAsync(cancellationToken);
                            foreach (var metric in newMetrics)
                                foreach (var rule in rules.Where(rule => rule.MetricName == metric.Name))
                                    if (App.AlertEvaluator.Evaluate(rule, metric, metric.Timestamp) is { } transition)
                                        await alerts.RecordTransitionAsync(rule, transition, cancellationToken);
                        }
                    }

                    if (DateTimeOffset.UtcNow - lastCleanup >= TimeSpan.FromHours(1))
                    {
                        var days = await history.GetRetentionDaysAsync(30, cancellationToken);
                        await history.CleanupAsync(TimeSpan.FromDays(days), DateTimeOffset.UtcNow, cancellationToken);
                        lastCleanup = DateTimeOffset.UtcNow;
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }
                catch (Exception ex) { App.WriteDiagnostic($"Local monitoring sample failed: {ex.GetType().Name}"); }
            } while (await timer.WaitForNextTickAsync(cancellationToken));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        finally { provider.Dispose(); }
    }

    public async ValueTask DisposeAsync()
    {
        await stop.CancelAsync();
        try { await loop; } catch (OperationCanceledException) { }
        stop.Dispose();
    }
}
