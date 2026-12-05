using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using MonitorHub.Core.Monitoring;

namespace MonitorHub_App;

public sealed partial class HistoryPage : Page
{
    public HistoryPage() => InitializeComponent();
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var names = await EngineIpcClient.GetMetricNamesAsync() ?? await App.MetricHistoryStore.ListMetricsAsync(Environment.MachineName);
            MetricBox.ItemsSource = names;
            if (names.Count > 0) MetricBox.SelectedIndex = 0;
            else HistoryStatus.Text = "No samples yet. Open My Computer to begin collecting local metrics.";
        }
        catch (Exception ex) { HistoryStatus.Text = $"Could not load metric list ({ex.GetType().Name})."; }
    }
    private async void OnMetricChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MetricBox.SelectedItem is not string name) return;
        try
        {
            var samples = await EngineIpcClient.GetHistoryAsync(name, DateTimeOffset.UtcNow.AddHours(-24)) ?? await App.MetricHistoryStore.ReadAsync(Environment.MachineName, name, DateTimeOffset.UtcNow.AddHours(-24));
            var available = samples.Where(m => m.Status == MetricStatus.Available && m.Value.HasValue).TakeLast(300).ToArray();
            MetricTitle.Text = name;
            HistoryStatus.Text = $"{available.Length} available samples · last 24 hours";
            HistoryRows.ItemsSource = samples.TakeLast(50).Reverse().Select(m => new TextBlock { Text = $"{m.Timestamp.LocalDateTime:g}    {(m.Value is double value ? $"{value:0.##} {m.Unit}" : m.Status.ToString())}" }).ToArray();
            HistoryChart.Children.Clear();
            if (available.Length >= 2)
            {
                var min = available.Min(m => m.Value!.Value); var max = available.Max(m => m.Value!.Value); var span = Math.Max(1e-9, max - min);
                var polyline = new Polyline { Stroke = (Brush)Application.Current.Resources["SystemAccentColorBrush"], StrokeThickness = 2 };
                for (var i = 0; i < available.Length; i++) polyline.Points.Add(new Point(i * Math.Max(1, HistoryChart.ActualWidth) / (available.Length - 1), HistoryChart.ActualHeight * (1 - (available[i].Value!.Value - min) / span)));
                HistoryChart.Children.Add(polyline);
            }
        }
        catch (Exception ex) { HistoryStatus.Text = $"Could not load history ({ex.GetType().Name})."; }
    }
}
