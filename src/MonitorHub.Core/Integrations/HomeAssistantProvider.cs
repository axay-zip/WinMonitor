using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using MonitorHub.Core.Monitoring;

namespace MonitorHub.Core.Integrations;

public sealed record HomeAssistantEntity(string EntityId, string Name, string DeviceClass, bool IsAvailable);

/// <summary>REST-only Home Assistant connector. It discovers metadata, but emits values only for explicitly selected entities.</summary>
public sealed class HomeAssistantProvider : IMetricProvider, IDisposable
{
    private const int MaxResponseBytes = 5 * 1024 * 1024;
    private readonly Uri baseUri;
    private readonly string token;
    private readonly HttpClient client;
    private readonly bool ownsClient;
    private readonly HashSet<string> selected;

    public string ProviderId => "home-assistant-rest";

    public HomeAssistantProvider(Uri baseUri, string token, IEnumerable<string>? selectedEntityIds = null, HttpClient? client = null)
    {
        ArgumentNullException.ThrowIfNull(baseUri);
        if (baseUri.Scheme is not ("http" or "https") || !string.IsNullOrEmpty(baseUri.UserInfo) || !string.IsNullOrEmpty(baseUri.Query) || !string.IsNullOrEmpty(baseUri.Fragment))
            throw new ArgumentException("Home Assistant URL must be HTTP(S) without embedded credentials, query, or fragment.", nameof(baseUri));
        if (baseUri.Scheme != Uri.UriSchemeHttps)
        {
            var localHost = baseUri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                (IPAddress.TryParse(baseUri.Host, out var address) && IPAddress.IsLoopback(address));
            if (!localHost) throw new ArgumentException("Use HTTPS for remote Home Assistant hosts. Plain HTTP is allowed only for loopback addresses.", nameof(baseUri));
        }
        if (string.IsNullOrWhiteSpace(token) || token.Length > 4096 || token.Any(char.IsControl)) throw new ArgumentException("Enter a valid long-lived access token.", nameof(token));
        this.baseUri = new Uri(baseUri.GetLeftPart(UriPartial.Authority) + "/");
        this.token = token;
        selected = new HashSet<string>(selectedEntityIds ?? [], StringComparer.OrdinalIgnoreCase);
        this.client = client ?? new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        ownsClient = client is null;
    }

    public async Task<IReadOnlyList<HomeAssistantEntity>> DiscoverAsync(CancellationToken cancellationToken = default)
    {
        using var document = await GetStatesAsync(cancellationToken);
        var result = new List<HomeAssistantEntity>();
        foreach (var entity in document.RootElement.EnumerateArray())
        {
            if (!entity.TryGetProperty("entity_id", out var idValue) || idValue.ValueKind != JsonValueKind.String) continue;
            var id = idValue.GetString()!;
            var attributes = entity.TryGetProperty("attributes", out var attrs) ? attrs : default;
            var name = GetString(attributes, "friendly_name") ?? id;
            var deviceClass = GetString(attributes, "device_class") ?? id.Split('.', 2)[0];
            var state = GetString(entity, "state");
            result.Add(new HomeAssistantEntity(id, name, deviceClass, state is not ("unknown" or "unavailable")));
        }
        return result;
    }

    public async Task<IReadOnlyList<Metric>> CollectAsync(CancellationToken cancellationToken)
    {
        if (selected.Count == 0) return [];
        using var document = await GetStatesAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var results = new List<Metric>();
        foreach (var entity in document.RootElement.EnumerateArray())
        {
            if (!entity.TryGetProperty("entity_id", out var idValue) || idValue.ValueKind != JsonValueKind.String) continue;
            var id = idValue.GetString()!;
            if (!selected.Contains(id)) continue;
            var state = GetString(entity, "state") ?? "unknown";
            var attributes = entity.TryGetProperty("attributes", out var attrs) ? attrs : default;
            var name = GetString(attributes, "friendly_name") ?? id;
            var unit = GetString(attributes, "unit_of_measurement") ?? "";
            var deviceClass = GetString(attributes, "device_class") ?? id.Split('.', 2)[0];
            var category = Category(deviceClass);
            var available = state is not ("unknown" or "unavailable");
            double? value = null;
            var status = available ? MetricStatus.Available : MetricStatus.Unavailable;
            if (available && !double.TryParse(state, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
            {
                if (state is "on" or "off") value = state == "on" ? 1 : 0;
                else status = MetricStatus.Unsupported;
            }
            else if (available && double.TryParse(state, NumberStyles.Float, CultureInfo.InvariantCulture, out var numeric) && double.IsFinite(numeric)) value = numeric;
            else if (available) status = MetricStatus.Unavailable;
            results.Add(new Metric(baseUri.Host, $"{name} ({id})", category, status == MetricStatus.Available ? value : null, unit, status, now, ProviderId,
                status == MetricStatus.Unsupported ? "Selected entity state is not a numeric or on/off sensor." : status == MetricStatus.Unavailable ? "Entity state is unavailable." : null));
        }
        foreach (var missing in selected.Except(results.Select(metric => ExtractEntityId(metric.Name)), StringComparer.OrdinalIgnoreCase))
            results.Add(new Metric(baseUri.Host, missing, "smart-home", null, "", MetricStatus.Unavailable, now, ProviderId, "Selected entity was not present in the Home Assistant response."));
        return results;
    }

    private async Task<JsonDocument> GetStatesAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUri, "api/states"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is > MaxResponseBytes) throw new InvalidDataException("Home Assistant response exceeded the 5 MiB limit.");
        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream(); var chunk = new byte[8192];
        while (true)
        {
            var read = await input.ReadAsync(chunk, cancellationToken);
            if (read == 0) break;
            if (buffer.Length + read > MaxResponseBytes) throw new InvalidDataException("Home Assistant response exceeded the 5 MiB limit.");
            buffer.Write(chunk, 0, read);
        }
        return JsonDocument.Parse(buffer.ToArray());
    }

    private static string? GetString(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string Category(string deviceClass) => deviceClass.ToLowerInvariant() switch
    {
        "temperature" => "temperature", "humidity" => "humidity", "power" => "power", "energy" => "energy", "battery" => "battery", _ => "smart-home"
    };

    private static string ExtractEntityId(string metricName)
    {
        var open = metricName.LastIndexOf('('); var close = metricName.LastIndexOf(')');
        return open >= 0 && close > open ? metricName[(open + 1)..close] : metricName;
    }

    public void Dispose() { if (ownsClient) client.Dispose(); }
}
