namespace MonitorHub.Core.Monitoring;

public enum AlertSeverity { Warning, Critical }
public enum AlertOperator { GreaterThan, LessThan }

public sealed record AlertRule(string Id, string Name, string MetricName, AlertOperator Operator,
    double Threshold, AlertSeverity Severity, TimeSpan Cooldown, double Hysteresis = 0, bool Enabled = true);

public sealed class AlertEvaluator
{
    private readonly Dictionary<string, DateTimeOffset> activeSince = new();
    private readonly Dictionary<string, DateTimeOffset> lastRaised = new();

    public void Restore(string ruleId, DateTimeOffset started, bool isActive)
    {
        lastRaised[ruleId] = started;
        if (isActive) activeSince[ruleId] = started;
        else activeSince.Remove(ruleId);
    }

    public AlertTransition? Evaluate(AlertRule rule, Metric metric, DateTimeOffset now)
    {
        if (!rule.Enabled || metric.Status != MetricStatus.Available || metric.Value is not double value || metric.Name != rule.MetricName) return null;
        var isActive = activeSince.ContainsKey(rule.Id);
        var exceeded = rule.Operator == AlertOperator.GreaterThan ? value > rule.Threshold : value < rule.Threshold;
        var recovered = rule.Operator == AlertOperator.GreaterThan ? value < rule.Threshold - rule.Hysteresis : value > rule.Threshold + rule.Hysteresis;
        if (!isActive && exceeded && (!lastRaised.TryGetValue(rule.Id, out var last) || now - last >= rule.Cooldown))
        {
            activeSince[rule.Id] = now;
            lastRaised[rule.Id] = now;
            return new AlertTransition(rule.Id, true, rule.Severity, $"{metric.Name} crossed {rule.Operator} threshold {rule.Threshold} {metric.Unit}.", now);
        }
        if (isActive && recovered)
        {
            activeSince.Remove(rule.Id);
            return new AlertTransition(rule.Id, false, rule.Severity, $"{metric.Name} recovered to {value} {metric.Unit}.", now);
        }
        return null;
    }
}

public sealed record AlertTransition(string RuleId, bool IsActive, AlertSeverity Severity, string Message, DateTimeOffset Timestamp);
