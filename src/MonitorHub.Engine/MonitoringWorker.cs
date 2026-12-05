using MonitorHub.Core.Monitoring;
using MonitorHub.Core.Persistence;
using MonitorHub.WindowsProviders;

namespace MonitorHub.Engine;

public sealed class MonitoringWorker(ILogger<MonitoringWorker> logger, LocalWindowsMetricProvider provider,
    MetricHistoryStore store, AlertRuleStore alertStore) : BackgroundService
{
    private readonly AlertEvaluator evaluator = new();
    private int cleanupCounter;

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await store.InitializeAsync(cancellationToken);
        var previousEvents = await alertStore.ListEventsAsync(cancellationToken);
        foreach (var item in previousEvents.GroupBy(item => item.RuleId).Select(group => group.OrderByDescending(item => item.StartedUtc).First()))
            evaluator.Restore(item.RuleId, item.StartedUtc, item.RecoveredUtc is null);
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        do
        {
            try
            {
                var metrics = await provider.CollectAsync(stoppingToken);
                await store.AddAsync(metrics, stoppingToken);
                var rules = await alertStore.ListRulesAsync(stoppingToken);
                foreach (var metric in metrics)
                    foreach (var rule in rules.Where(rule => rule.MetricName == metric.Name))
                        if (evaluator.Evaluate(rule, metric, metric.Timestamp) is { } transition)
                            await alertStore.RecordTransitionAsync(rule, transition, stoppingToken);
                if (++cleanupCounter >= 240)
                {
                    cleanupCounter = 0;
                    var retentionDays = await store.GetRetentionDaysAsync(30, stoppingToken);
                    await store.CleanupAsync(TimeSpan.FromDays(retentionDays), DateTimeOffset.UtcNow, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError("Monitoring cycle failed ({ErrorType}); the service will retry next interval.", ex.GetType().Name); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public override void Dispose() { provider.Dispose(); base.Dispose(); }
}
