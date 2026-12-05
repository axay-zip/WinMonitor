namespace MonitorHub.Core.Monitoring;

public enum MetricStatus { Available, Unsupported, Unavailable }

public sealed record Metric(
    string DeviceId,
    string Name,
    string Category,
    double? Value,
    string Unit,
    MetricStatus Status,
    DateTimeOffset Timestamp,
    string Source,
    string? Detail = null);

public interface IMetricProvider
{
    string ProviderId { get; }
    Task<IReadOnlyList<Metric>> CollectAsync(CancellationToken cancellationToken);
}
