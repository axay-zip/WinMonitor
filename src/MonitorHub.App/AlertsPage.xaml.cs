using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MonitorHub.Core.Monitoring;
using MonitorHub.Core.Persistence;

namespace MonitorHub_App;

public sealed partial class AlertsPage : Page
{
    public AlertsPage() => InitializeComponent();
    private async void OnLoaded(object sender, RoutedEventArgs e) => await LoadEventsAsync();

    private async void OnSaveRule(object sender, RoutedEventArgs e)
    {
        if (!double.TryParse(ThresholdBox.Text, out var threshold) || !double.IsFinite(threshold) || !double.TryParse(HysteresisBox.Text, out var hysteresis) || hysteresis < 0 || !int.TryParse(CooldownBox.Text, out var cooldown) || cooldown < 0)
        { RuleStatus.Text = "Enter a finite threshold, nonnegative recovery margin, and nonnegative cooldown."; return; }
        try
        {
            var rule = new AlertRule(Guid.NewGuid().ToString("N"), RuleNameBox.Text.Trim(), MetricNameBox.Text.Trim(), OperatorBox.SelectedIndex == 0 ? AlertOperator.GreaterThan : AlertOperator.LessThan, threshold, SeverityBox.SelectedIndex == 0 ? AlertSeverity.Warning : AlertSeverity.Critical, TimeSpan.FromSeconds(cooldown), hysteresis);
            if (!await EngineIpcClient.SaveAlertRuleAsync(rule)) await App.AlertRuleStore.SaveRuleAsync(rule);
            RuleStatus.Text = "Rule saved. It will evaluate as matching measurements arrive.";
        }
        catch (ArgumentException ex) { RuleStatus.Text = ex.Message; }
        catch (Exception ex) { RuleStatus.Text = $"Could not save rule ({ex.GetType().Name})."; }
    }

    private async void OnAcknowledge(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is string id)
        {
            try
            {
                if (!await EngineIpcClient.AcknowledgeAlertAsync(id)) await App.AlertRuleStore.AcknowledgeAsync(id, DateTimeOffset.UtcNow);
                await LoadEventsAsync();
            }
            catch (Exception ex) { RuleStatus.Text = $"Could not acknowledge alert ({ex.GetType().Name})."; }
        }
    }

    private async Task LoadEventsAsync()
    {
        try
        {
            var events = await EngineIpcClient.GetAlertEventsAsync() ?? await App.AlertRuleStore.ListEventsAsync();
            EventsList.ItemsSource = events.Select(item => new AlertEventView(item.Id, item.Message,
                $"{item.Severity} · {item.StartedUtc.LocalDateTime:g}" + (item.RecoveredUtc is null ? " · active" : $" · recovered {item.RecoveredUtc.Value.LocalDateTime:g}") + (item.AcknowledgedUtc is null ? "" : " · acknowledged"))).ToArray();
        }
        catch (Exception ex) { RuleStatus.Text = $"Could not load alert history ({ex.GetType().Name})."; }
    }
}

public sealed record AlertEventView(string Id, string Message, string Metadata);
