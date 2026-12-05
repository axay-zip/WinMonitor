using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Collections.ObjectModel;
using MonitorHub.Core.Monitoring;
using MonitorHub.Core.Persistence;

namespace MonitorHub_App;

public sealed partial class OverviewPage : Page
{
    private readonly DispatcherTimer refreshTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    public ObservableCollection<DashboardCard> Cards { get; } = [];

    public OverviewPage()
    {
        InitializeComponent();
        WidgetList.ItemsSource = Cards;
        Loaded += OnLoaded;
        Unloaded += (_, _) => refreshTimer.Stop();
        refreshTimer.Tick += async (_, _) => await RefreshWidgetsAsync();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateResponsiveLayout(PageContent.ActualWidth);
        await RefreshWidgetsAsync();
        refreshTimer.Start();
    }

    private async Task RefreshWidgetsAsync()
    {
        try
        {
            var layout = await App.DashboardLayoutStore.ListAsync();
            var samples = await App.MetricHistoryStore.ReadRecentAsync(Environment.MachineName);
            var latest = samples.GroupBy(metric => metric.Name).ToDictionary(group => group.Key, group => group.Last());
            OverviewStatus.Text = latest.Count > 0 ? "Local monitoring active" : "Starting local monitoring…";
            OverviewCpu.Text = $"CPU    {Summary(latest, "CPU utilization")}";
            OverviewMemory.Text = $"Memory    {Summary(latest, "Memory utilization")}";
            var overviewStorage = latest.Values.Where(metric => metric.Category == "storage").OrderByDescending(metric => metric.Timestamp).FirstOrDefault();
            OverviewStorage.Text = $"Storage    {(overviewStorage is null ? "Waiting for sample" : Format(overviewStorage))}";
            var overviewTemperature = latest.Values.Where(metric => metric.Name.Contains("Temperature", StringComparison.OrdinalIgnoreCase)).OrderByDescending(metric => metric.Timestamp).FirstOrDefault();
            OverviewTemperature.Text = $"Temperature    {(overviewTemperature is null ? "No sensor exposed" : Format(overviewTemperature))}";
            OverviewChartStatus.Text = latest.TryGetValue("CPU utilization", out var cpu) && cpu.Status == MetricStatus.Available
                ? $"CPU {Format(cpu)} · collecting every 5 seconds"
                : "Collecting the first CPU samples…";
            var events = await EngineIpcClient.GetAlertEventsAsync() ?? await App.AlertRuleStore.ListEventsAsync();
            var activeAlerts = events.Count(item => item.RecoveredUtc is null);
            Cards.Clear();
            foreach (var widget in layout.Where(item => item.Enabled))
            {
                var card = widget.Id switch
                {
                    "cpu" => MetricCardFor(widget, latest, "CPU utilization"),
                    "memory" => MetricCardFor(widget, latest, "Memory utilization"),
                    "temperatures" => new DashboardCard(widget.Title, latest.Values.LastOrDefault(m => m.Category.Contains("Cpu", StringComparison.OrdinalIgnoreCase) && m.Name.Contains("Temperature", StringComparison.OrdinalIgnoreCase)) is { } temperature ? Format(temperature) : "No sensor exposed", "LibreHardwareMonitor reports only sensors supported by this computer."),
                    "cpu-history" => new DashboardCard(widget.Title, $"{samples.Count(m => m.Name == "CPU utilization" && m.Status == MetricStatus.Available)} samples", "Locally stored history"),
                    "storage" => new DashboardCard(widget.Title, latest.Values.LastOrDefault(m => m.Name.StartsWith("Storage ", StringComparison.Ordinal)) is { } storage ? Format(storage) : "No fixed drives", "Latest fixed-drive utilization"),
                    "alerts" => new DashboardCard(widget.Title, activeAlerts.ToString(), activeAlerts == 0 ? "No active alerts" : "Unrecovered alert events"),
                    _ => new DashboardCard(widget.Title, "Unavailable", "Unknown widget type")
                };
                Cards.Add(card);
            }
            WidgetEmpty.Visibility = Cards.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch { WidgetEmpty.Text = "Dashboard data is temporarily unavailable."; WidgetEmpty.Visibility = Visibility.Visible; }
    }

    private static DashboardCard MetricCardFor(DashboardWidget widget, Dictionary<string, Metric> latest, string name) =>
        latest.TryGetValue(name, out var metric) ? new DashboardCard(widget.Title, Format(metric), metric.Status == MetricStatus.Available ? $"Updated {metric.Timestamp.LocalDateTime:t}" : metric.Status.ToString()) : new DashboardCard(widget.Title, "Not collected", "Local monitoring is starting; first samples arrive shortly.");

    private static string Format(Metric metric) => metric.Status == MetricStatus.Available && metric.Value is double value ? $"{value:0.##} {metric.Unit}".Trim() : metric.Status.ToString();

    private static string Summary(Dictionary<string, Metric> latest, string name) =>
        latest.TryGetValue(name, out var metric) ? Format(metric) : "Waiting for sample";

    private void OnPageSizeChanged(object sender, SizeChangedEventArgs args) => UpdateResponsiveLayout(args.NewSize.Width);

    private void UpdateResponsiveLayout(double width)
    {
        if (MetricsGrid is null) return;
        SetGrid(MetricsGrid, width >= 1050 ? 4 : width >= 600 ? 2 : 1);
        SetGrid(DetailGrid, width >= 900 ? 2 : 1);
        SetGrid(ActivityGrid, width >= 1000 ? 2 : 1);
    }

    private static void SetGrid(Grid grid, int columns)
    {
        grid.ColumnDefinitions.Clear();
        grid.RowDefinitions.Clear();
        for (var i = 0; i < columns; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var children = grid.Children;
        var rows = (int)Math.Ceiling(children.Count / (double)columns);
        for (var i = 0; i < rows; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < children.Count; i++)
        {
            if (children[i] is FrameworkElement element)
            {
                Grid.SetColumn(element, i % columns);
                Grid.SetRow(element, i / columns);
            }
        }
    }
}

public sealed class DashboardCard
{
    public string Title { get; set; } = "";
    public string Value { get; set; } = "";
    public string Detail { get; set; } = "";
    public DashboardCard() { }
    public DashboardCard(string title, string value, string detail) { Title = title; Value = value; Detail = detail; }
}
