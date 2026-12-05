using System.Net;
using MonitorHub.Core.Integrations;
using MonitorHub.Core.Monitoring;

namespace MonitorHub.Core.Tests;

public sealed class HomeAssistantTests
{
    [Fact]
    public async Task Provider_OnlyEmitsExplicitlySelectedEntities()
    {
        const string payload = """
            [
              {"entity_id":"sensor.kitchen_temp","state":"21.5","attributes":{"friendly_name":"Kitchen","device_class":"temperature","unit_of_measurement":"°C"}},
              {"entity_id":"sensor.private_power","state":"900","attributes":{"device_class":"power","unit_of_measurement":"W"}},
              {"entity_id":"sensor.garden_humidity","state":"unavailable","attributes":{"device_class":"humidity","unit_of_measurement":"%"}}
            ]
            """;
        using var client = new HttpClient(new StubHandler(request =>
        {
            Assert.Equal("Bearer placeholder-token", request.Headers.Authorization?.ToString());
            Assert.Equal("/api/states", request.RequestUri?.AbsolutePath);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(payload) };
        }));
        using var provider = new HomeAssistantProvider(new Uri("http://127.0.0.1:8123"), "placeholder-token", ["sensor.kitchen_temp", "sensor.garden_humidity"], client);

        var found = await provider.DiscoverAsync();
        var metrics = await provider.CollectAsync(CancellationToken.None);

        Assert.Equal(3, found.Count);
        Assert.Equal(2, metrics.Count);
        Assert.Contains(metrics, metric => metric.Category == "temperature" && metric.Value == 21.5 && metric.Unit == "°C");
        Assert.Contains(metrics, metric => metric.Status == MetricStatus.Unavailable && metric.Value is null);
        Assert.DoesNotContain(metrics, metric => metric.Name.Contains("private_power", StringComparison.Ordinal));
    }

    [Fact]
    public void Provider_RequiresTlsForNonLoopbackHosts() =>
        Assert.Throws<ArgumentException>(() => new HomeAssistantProvider(new Uri("http://homeassistant.example.invalid:8123"), "placeholder-token"));

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(send(request));
    }
}
