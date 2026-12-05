using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using MonitorHub.Core.Monitoring;
using MonitorHub.WindowsProviders;

namespace MonitorHub_App;

public sealed partial class MyComputerPage : Page
{
    private readonly LocalWindowsMetricProvider provider = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly SemaphoreSlim sampling = new(1, 1);
    private CancellationTokenSource? lifetime;
    private bool firstSample = true;
    public ObservableCollection<MetricCard> Metrics { get; } = [];

    public MyComputerPage()
    {
        InitializeComponent();
        timer.Tick += OnTick;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        lifetime = new CancellationTokenSource();
        await SampleAsync(lifetime.Token);
        timer.Start();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        timer.Stop();
        lifetime?.Cancel();
        lifetime?.Dispose();
        lifetime = null;
        provider.Dispose();
    }

    private async void OnTick(object? sender, object e)
    {
        if (lifetime is { IsCancellationRequested: false } active) await SampleAsync(active.Token);
    }

    private async Task SampleAsync(CancellationToken cancellationToken)
    {
        if (!await sampling.WaitAsync(0, cancellationToken)) return;
        try
        {
            var serviceMetrics = await EngineIpcClient.GetLatestAsync(cancellationToken);
            var serviceActive = serviceMetrics is { Count: > 0 };
            var collected = serviceActive ? serviceMetrics! : await Task.Run(() => provider.CollectAsync(cancellationToken), cancellationToken);
            IReadOnlyList<Metric> previous = serviceActive ? await App.MetricHistoryStore.ReadRecentAsync(Environment.MachineName, 256, cancellationToken) : Array.Empty<Metric>();
            var lastStored = previous.GroupBy(metric => metric.Name).ToDictionary(group => group.Key, group => group.Max(metric => metric.Timestamp));
            var newSamples = serviceActive ? collected.Where(metric => !lastStored.TryGetValue(metric.Name, out var last) || metric.Timestamp > last).ToArray() : collected.ToArray();
            if (newSamples.Length > 0) await App.MetricHistoryStore.AddAsync(newSamples, cancellationToken);
            if (serviceActive && !App.ServiceRetentionSynchronized)
            {
                var days = await App.MetricHistoryStore.GetRetentionDaysAsync(30, cancellationToken);
                App.ServiceRetentionSynchronized = await EngineIpcClient.SetRetentionDaysAsync(days, cancellationToken);
            }
            if (DateTimeOffset.UtcNow - App.LastLocalHistoryCleanupUtc >= TimeSpan.FromHours(1))
            {
                var days = await App.MetricHistoryStore.GetRetentionDaysAsync(30, cancellationToken);
                await App.MetricHistoryStore.CleanupAsync(TimeSpan.FromDays(days), DateTimeOffset.UtcNow, cancellationToken);
                App.LastLocalHistoryCleanupUtc = DateTimeOffset.UtcNow;
            }
            if (!serviceActive)
            {
                var rules = await App.AlertRuleStore.ListRulesAsync(cancellationToken);
                foreach (var metric in collected)
                    foreach (var rule in rules.Where(rule => rule.MetricName == metric.Name))
                        if (App.AlertEvaluator.Evaluate(rule, metric, metric.Timestamp) is { } transition)
                            await App.AlertRuleStore.RecordTransitionAsync(rule, transition, cancellationToken);
            }
            await App.DispatcherQueue.EnqueueAsync(() =>
            {
                Metrics.Clear();
                foreach (var metric in collected.Where(m => m.Category is "cpu" or "memory" or "storage" || m.Name.Contains("Temperature", StringComparison.OrdinalIgnoreCase) || m.Name.Contains("GPU", StringComparison.OrdinalIgnoreCase)).Take(36))
                {
                    var value = metric.Status switch
                    {
                        MetricStatus.Available when metric.Value is double number => $"{number:0.##} {metric.Unit}".Trim(),
                        MetricStatus.Unsupported => "Unsupported",
                        _ => "Unavailable"
                    };
                    Metrics.Add(new MetricCard(metric.Name, value, metric.Detail ?? $"{metric.Category} · {metric.Source}"));
                }
                ProviderStatus.Text = serviceActive
                    ? $"Background engine connected · latest sample {collected.Max(metric => metric.Timestamp).LocalDateTime:t} · collection continues when the app closes"
                    : $"Local collector · updated {DateTimeOffset.Now:t} · 5 second interval · install the background engine for continued collection after closing";
            });
            if (firstSample)
            {
                firstSample = false;
                await DrawCpuHistoryAsync(cancellationToken);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!cancellationToken.IsCancellationRequested)
                await App.DispatcherQueue.EnqueueAsync(() => ProviderStatus.Text = $"Local collection error: {ex.GetType().Name}");
        }
        finally { sampling.Release(); }
        if (!cancellationToken.IsCancellationRequested) await DrawCpuHistoryAsync(cancellationToken);
    }

    private async Task DrawCpuHistoryAsync(CancellationToken cancellationToken)
    {
        var samples = await App.MetricHistoryStore.ReadAsync(Environment.MachineName, "CPU utilization", DateTimeOffset.UtcNow.AddMinutes(-10), cancellationToken);
        var points = samples.Where(m => m.Status == MetricStatus.Available && m.Value is not null).TakeLast(60).ToArray();
        await App.DispatcherQueue.EnqueueAsync(() =>
        {
            CpuChart.Children.Clear();
            if (points.Length < 2) return;
            var line = new Polyline { Stroke = (Brush)Application.Current.Resources["SystemAccentColorBrush"], StrokeThickness = 2 };
            for (var i = 0; i < points.Length; i++)
                line.Points.Add(new Point(i * Math.Max(1, CpuChart.ActualWidth) / (points.Length - 1), CpuChart.ActualHeight * (1 - Math.Clamp(points[i].Value!.Value, 0, 100) / 100d)));
            CpuChart.Children.Add(line);
        });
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
