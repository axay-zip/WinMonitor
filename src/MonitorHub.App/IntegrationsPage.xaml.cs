using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MonitorHub.Core.Integrations;

namespace MonitorHub_App;

public sealed partial class IntegrationsPage : Page
{
    public IntegrationsPage() => InitializeComponent();

    private async void OnPoll(object sender, RoutedEventArgs e)
    {
        if (PollButton.IsEnabled is false) return;
        PollButton.IsEnabled = false; PollProgress.IsActive = true;
        try
        {
            if (!Uri.TryCreate(EndpointBox.Text.Trim(), UriKind.Absolute, out var endpoint)) throw new ArgumentException("Enter an absolute HTTP(S) Node Exporter URL.");
            using var provider = new NodeExporterProvider(endpoint);
            var metrics = await provider.CollectAsync(CancellationToken.None);
            await App.MetricHistoryStore.AddAsync(metrics);
            MetricList.ItemsSource = metrics.Select(metric => new IntegrationMetric(metric.Name, metric.Status == MonitorHub.Core.Monitoring.MetricStatus.Available ? $"{metric.Value:0.##} {metric.Unit}".Trim() : metric.Status.ToString(), $"{metric.DeviceId} · {metric.Source}")).ToArray();
            IntegrationStatus.Text = $"Collected {metrics.Count} metrics from the selected endpoint at {DateTimeOffset.Now:t}. Samples were written to local history.";
        }
        catch (Exception ex)
        {
            App.WriteDiagnostic($"Node Exporter poll failed: {ex.GetType().Name}");
            IntegrationStatus.Text = ex is ArgumentException ? ex.Message : $"The endpoint could not be read ({ex.GetType().Name}). Check its address and local firewall.";
        }
        finally { PollButton.IsEnabled = true; PollProgress.IsActive = false; }
    }
}

public sealed record IntegrationMetric(string Name, string Display, string Source);
