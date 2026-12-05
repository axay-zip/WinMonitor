using System.Net;
using MonitorHub.Core.Integrations;

namespace MonitorHub.Core.Tests;

public sealed class NodeExporterTests
{
    [Fact]
    public async Task Provider_MapsOnlyValuesReturnedByExporter()
    {
        const string payload = """
            # HELP node_memory_MemTotal_bytes Memory information field MemTotal_bytes.
            node_memory_MemTotal_bytes 1000
            node_memory_MemAvailable_bytes 250
            node_filesystem_size_bytes{mountpoint="/",fstype="ext4"} 4000
            node_filesystem_avail_bytes{mountpoint="/",fstype="ext4"} 1000
            """;
        using var client = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(payload) }));
        using var provider = new NodeExporterProvider(new Uri("http://pi.example.invalid:9100"), client);
        var metrics = await provider.CollectAsync(CancellationToken.None);

        Assert.Contains(metrics, metric => metric.Name == "Memory utilization" && metric.Value == 75);
        Assert.Contains(metrics, metric => metric.Name == "Memory available" && metric.Value == 250);
        Assert.Contains(metrics, metric => metric.Name == "Storage /" && metric.Value == 75);
        Assert.Contains(metrics, metric => metric.Name == "CPU utilization" && metric.Status == MonitorHub.Core.Monitoring.MetricStatus.Unsupported);
    }

    [Theory]
    [InlineData("file:///etc/passwd")]
    [InlineData("http://user:password@pi.example.invalid")]
    [InlineData("https://pi.example.invalid/?token=secret")]
    public void Provider_RejectsUnsafeEndpoints(string address) =>
        Assert.Throws<ArgumentException>(() => new NodeExporterProvider(new Uri(address)));

    [Fact]
    public async Task Provider_ComputesCpuFromCounterDeltas()
    {
        var sample = 0;
        using var client = new HttpClient(new StubHandler(_ =>
        {
            sample++;
            var payload = $"node_cpu_seconds_total{{cpu=\"2\",mode=\"idle\"}} {sample * 10}\nnode_cpu_seconds_total{{cpu=\"2\",mode=\"user\"}} {sample * 5}\n";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(payload) };
        }));
        using var provider = new NodeExporterProvider(new Uri("http://pi.example.invalid:9100"), client);

        var first = await provider.CollectAsync(CancellationToken.None);
        var second = await provider.CollectAsync(CancellationToken.None);

        Assert.Contains(first, metric => metric.Name == "CPU utilization" && metric.Status == MonitorHub.Core.Monitoring.MetricStatus.Unavailable);
        Assert.Contains(second, metric => metric.Name == "CPU utilization" && metric.Value is > 33.3 and < 33.4);
        Assert.Contains(second, metric => metric.Name == "CPU core 2 utilization" && metric.Value is > 33.3 and < 33.4);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(send(request));
    }
}
