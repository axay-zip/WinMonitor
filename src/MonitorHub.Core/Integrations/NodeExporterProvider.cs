using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using MonitorHub.Core.Monitoring;

namespace MonitorHub.Core.Integrations;

/// <summary>Reads a user-configured Prometheus Node Exporter endpoint without requiring Prometheus or Grafana.</summary>
public sealed class NodeExporterProvider : IMetricProvider, IDisposable
{
    private const int MaximumResponseBytes = 1_048_576;
    private readonly Uri endpoint;
    private readonly HttpClient client;
    private readonly bool ownsClient;
    private readonly Dictionary<string, double> previousCpu = new(StringComparer.Ordinal);

    public string ProviderId => "node-exporter";

    public NodeExporterProvider(Uri endpoint, HttpClient? client = null)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        if (endpoint.Scheme is not ("http" or "https") || !string.IsNullOrEmpty(endpoint.UserInfo) || !string.IsNullOrEmpty(endpoint.Query) || !string.IsNullOrEmpty(endpoint.Fragment))
            throw new ArgumentException("Node Exporter endpoint must be HTTP(S) without embedded credentials, query, or fragment.", nameof(endpoint));
        this.endpoint = new Uri(endpoint, "/metrics");
        this.client = client ?? new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        ownsClient = client is null;
    }

    public async Task<IReadOnlyList<Metric>> CollectAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is > MaximumResponseBytes)
            throw new InvalidDataException("Node Exporter response exceeded the 1 MiB limit.");
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        while (true)
        {
            var read = await stream.ReadAsync(chunk, cancellationToken);
            if (read == 0) break;
            if (buffer.Length + read > MaximumResponseBytes) throw new InvalidDataException("Node Exporter response exceeded the 1 MiB limit.");
            buffer.Write(chunk, 0, read);
        }
        var parsed = NodeExporterParser.Parse(Encoding.UTF8.GetString(buffer.ToArray()));
        var now = DateTimeOffset.UtcNow;
        var metrics = new List<Metric>();
        if (parsed.TryGetValue("node_memory_MemTotal_bytes", out var total) && parsed.TryGetValue("node_memory_MemAvailable_bytes", out var available) && total > 0)
        {
            var used = Math.Max(0, total - available);
            metrics.Add(new Metric(endpoint.Host, "Memory used", "memory", used, "bytes", MetricStatus.Available, now, ProviderId));
            metrics.Add(new Metric(endpoint.Host, "Memory available", "memory", available, "bytes", MetricStatus.Available, now, ProviderId));
            metrics.Add(new Metric(endpoint.Host, "Memory utilization", "memory", used * 100d / total, "%", MetricStatus.Available, now, ProviderId));
        }
        else metrics.Add(new Metric(endpoint.Host, "Memory utilization", "memory", null, "%", MetricStatus.Unsupported, now, ProviderId,
            "The exporter did not expose both standard memory counters."));
        if (parsed.TryGetValue("node_cpu_seconds_total", out _))
        {
            // The parser aggregates counters by label tuple; use the raw per-series values for per-core deltas.
            var cpuByCore = NodeExporterParser.ParseCpuCounters(Encoding.UTF8.GetString(buffer.ToArray()));
            var current = cpuByCore.ToDictionary(pair => pair.Key, pair => pair.Value.Total, StringComparer.Ordinal);
            if (previousCpu.Count > 0)
            {
                var coreLoads = new List<(string Id, double Load)>();
                foreach (var core in cpuByCore.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    if (!previousCpu.TryGetValue(core.Key, out var previousTotal) || core.Value.Total <= previousTotal || !previousCpu.TryGetValue(core.Key + ":idle", out var previousIdle)) continue;
                    var totalDelta = core.Value.Total - previousTotal;
                    var idleDelta = Math.Max(0, core.Value.Idle - previousIdle);
                    if (totalDelta > 0) coreLoads.Add((core.Key, Math.Clamp(100d * (totalDelta - idleDelta) / totalDelta, 0, 100)));
                }
                if (coreLoads.Count > 0)
                {
                    metrics.Add(new Metric(endpoint.Host, "CPU utilization", "cpu", coreLoads.Average(item => item.Load), "%", MetricStatus.Available, now, ProviderId));
                    foreach (var core in coreLoads) metrics.Add(new Metric(endpoint.Host, $"CPU core {core.Id} utilization", "cpu", core.Load, "%", MetricStatus.Available, now, ProviderId));
                }
            }
            else
                metrics.Add(new Metric(endpoint.Host, "CPU utilization", "cpu", null, "%", MetricStatus.Unavailable, now, ProviderId, "Waiting for a second exporter sample."));
            previousCpu.Clear();
            foreach (var core in cpuByCore) { previousCpu[core.Key] = current[core.Key]; previousCpu[core.Key + ":idle"] = core.Value.Idle; }
        }
        else metrics.Add(new Metric(endpoint.Host, "CPU utilization", "cpu", null, "%", MetricStatus.Unsupported, now, ProviderId, "The exporter did not expose standard CPU counters."));

        var filesystems = NodeExporterParser.ParseFilesystems(Encoding.UTF8.GetString(buffer.ToArray()));
        foreach (var item in filesystems.Where(item => item.Size > 0 && item.Available >= 0))
            metrics.Add(new Metric(endpoint.Host, $"Storage {item.Mount}", "storage", Math.Clamp(100d * (item.Size - item.Available) / item.Size, 0, 100), "%", MetricStatus.Available, now, ProviderId));
        if (metrics.Count == 0) metrics.Add(new Metric(endpoint.Host, "Node Exporter", "remote", null, "", MetricStatus.Unsupported, now, ProviderId, "No supported standard metrics were present in the response."));
        return metrics;
    }

    public void Dispose() { if (ownsClient) client.Dispose(); }
}

public static class NodeExporterParser
{
    private static readonly Regex CpuLabel = new("(?:^|,)cpu=\"([^\"]+)\"", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex ModeLabel = new("(?:^|,)mode=\"([^\"]+)\"", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex MountLabel = new("(?:^|,)mountpoint=\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    public static Dictionary<string, double> Parse(string exposition)
    {
        var values = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var line in exposition.Split('\n'))
        {
            if (TryParseSample(line, out var name, out _, out var value)) values[name] = value;
        }
        return values;
    }

    internal static Dictionary<string, (double Total, double Idle)> ParseCpuCounters(string exposition)
    {
        var cpu = new Dictionary<string, (double Total, double Idle)>(StringComparer.Ordinal);
        foreach (var line in exposition.Split('\n'))
        {
            if (!TryParseSample(line, out var name, out var labels, out var value) || name != "node_cpu_seconds_total") continue;
            var coreMatch = CpuLabel.Match(labels); var modeMatch = ModeLabel.Match(labels);
            if (!coreMatch.Success || !modeMatch.Success) continue;
            var id = coreMatch.Groups[1].Value;
            var current = cpu.GetValueOrDefault(id);
            cpu[id] = (current.Total + value, current.Idle + (modeMatch.Groups[1].Value == "idle" ? value : 0));
        }
        return cpu;
    }

    internal static List<(string Mount, double Size, double Available)> ParseFilesystems(string exposition)
    {
        var sizes = new Dictionary<string, double>(StringComparer.Ordinal);
        var available = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var line in exposition.Split('\n'))
        {
            if (!TryParseSample(line, out var name, out var labels, out var value) || name is not ("node_filesystem_size_bytes" or "node_filesystem_avail_bytes")) continue;
            var mount = MountLabel.Match(labels);
            if (!mount.Success) continue;
            var key = mount.Groups[1].Value;
            if (name.EndsWith("size_bytes", StringComparison.Ordinal)) sizes[key] = value; else available[key] = value;
        }
        return sizes.Where(pair => available.ContainsKey(pair.Key)).Select(pair => (pair.Key, pair.Value, available[pair.Key])).ToList();
    }

    private static bool TryParseSample(string line, out string name, out string labels, out double value)
    {
        name = ""; labels = ""; value = 0;
        line = line.Trim();
        if (line.Length == 0 || line[0] == '#') return false;
        var split = line.LastIndexOfAny([' ', '\t']);
        if (split <= 0 || !double.TryParse(line[(split + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out value) || !double.IsFinite(value)) return false;
        var descriptor = line[..split];
        var brace = descriptor.IndexOf('{');
        name = brace < 0 ? descriptor : descriptor[..brace];
        labels = brace < 0 || !descriptor.EndsWith('}') ? "" : descriptor[(brace + 1)..^1];
        return name.Length > 0;
    }
}
