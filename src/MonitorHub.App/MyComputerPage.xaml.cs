using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using MonitorHub.Core.Monitoring;

namespace MonitorHub_App;

public sealed partial class MyComputerPage : Page
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(5) };
    private CancellationTokenSource? lifetime;
    public ObservableCollection<MetricCard> Metrics { get; } = [];

    public MyComputerPage()
    {
        InitializeComponent();
        timer.Tick += OnTick;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        lifetime?.Cancel(); lifetime?.Dispose(); lifetime = new CancellationTokenSource();
        await RefreshAsync(lifetime.Token);
        timer.Start();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        timer.Stop(); lifetime?.Cancel(); lifetime?.Dispose(); lifetime = null;
    }

    private async void OnTick(object? sender, object e)
    {
        if (lifetime is { IsCancellationRequested: false } active) await RefreshAsync(active.Token);
    }

    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        try
        {
            var latest = await App.MetricHistoryStore.ReadRecentAsync(Environment.MachineName, 512, cancellationToken);
            Metrics.Clear();
            foreach (var metric in latest.GroupBy(item => item.Name).Select(group => group.Last())
                         .Where(m => m.Category is "cpu" or "memory" or "storage" || m.Name.Contains("Temperature", StringComparison.OrdinalIgnoreCase) || m.Name.Contains("GPU", StringComparison.OrdinalIgnoreCase)).Take(48))
            {
                var value = metric.Status == MetricStatus.Available && metric.Value is double number
                    ? $"{number:0.##} {metric.Unit}".Trim()
                    : metric.Status.ToString();
                Metrics.Add(new MetricCard(metric.Name, value, metric.Detail ?? $"{metric.Category} · {metric.Source}"));
            }
            var engine = await EngineIpcClient.IsRunningAsync(cancellationToken);
            ProviderStatus.Text = engine
                ? "Background engine connected · collection continues when the app is closed"
                : "Local collection is active while MonitorHub is open. Install the optional background engine for continued collection.";
            await DrawCpuHistoryAsync(cancellationToken);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            App.WriteDiagnostic($"My Computer refresh failed: {ex.GetType().Name}");
            ProviderStatus.Text = "Local metrics are temporarily unavailable. See the MonitorHub diagnostic log.";
        }
    }

    private async Task DrawCpuHistoryAsync(CancellationToken cancellationToken)
    {
        var samples = await App.MetricHistoryStore.ReadAsync(Environment.MachineName, "CPU utilization", DateTimeOffset.UtcNow.AddMinutes(-10), cancellationToken);
        var points = samples.Where(m => m.Status == MetricStatus.Available && m.Value is not null).TakeLast(60).ToArray();
        CpuChart.Children.Clear();
        if (points.Length < 2) return;
        var line = new Polyline { Stroke = (Brush)Application.Current.Resources["SystemAccentColorBrush"], StrokeThickness = 2 };
        for (var i = 0; i < points.Length; i++)
            line.Points.Add(new Point(i * Math.Max(1, CpuChart.ActualWidth) / (points.Length - 1), CpuChart.ActualHeight * (1 - Math.Clamp(points[i].Value!.Value, 0, 100) / 100d)));
        CpuChart.Children.Add(line);
    }
}

public sealed class MetricCard
{
    public string Name { get; set; } = "";
    public string DisplayValue { get; set; } = "";
    public string Detail { get; set; } = "";
    public MetricCard() { }
    public MetricCard(string name, string displayValue, string detail) { Name = name; DisplayValue = displayValue; Detail = detail; }
}
