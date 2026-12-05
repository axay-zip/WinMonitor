using MonitorHub.Core.Monitoring;
using MonitorHub.Core.Persistence;
using Microsoft.Data.Sqlite;

namespace MonitorHub.Core.Tests;

public sealed class MonitoringTests
{
    [Fact]
    public void AlertEvaluator_OnlyUsesAvailableMetricsAndRecoversWithHysteresis()
    {
        var rule = new AlertRule("cpu-hot", "CPU temperature", "CPU temp", AlertOperator.GreaterThan, 80,
            AlertSeverity.Warning, TimeSpan.FromMinutes(1), Hysteresis: 5);
        var evaluator = new AlertEvaluator();
        var now = DateTimeOffset.UtcNow;
        Assert.Null(evaluator.Evaluate(rule, MetricAt(null, MetricStatus.Unsupported, now), now));
        Assert.True(evaluator.Evaluate(rule, MetricAt(84, MetricStatus.Available, now), now)!.IsActive);
        Assert.Null(evaluator.Evaluate(rule, MetricAt(78, MetricStatus.Available, now.AddSeconds(1)), now.AddSeconds(1)));
        Assert.False(evaluator.Evaluate(rule, MetricAt(74, MetricStatus.Available, now.AddSeconds(2)), now.AddSeconds(2))!.IsActive);
    }

    [Fact]
    public void AlertEvaluator_DeduplicatesDuringCooldown()
    {
        var rule = new AlertRule("memory", "Memory high", "Memory %", AlertOperator.GreaterThan, 90,
            AlertSeverity.Critical, TimeSpan.FromMinutes(5));
        var evaluator = new AlertEvaluator(); var now = DateTimeOffset.UtcNow;
        var high = new Metric("test-device", "Memory %", "memory", 95, "%", MetricStatus.Available, now, "placeholder-provider");
        var recovered = high with { Value = 70, Timestamp = now.AddSeconds(1) };
        var highAgain = high with { Timestamp = now.AddSeconds(2) };
        Assert.NotNull(evaluator.Evaluate(rule, high, now));
        evaluator.Evaluate(rule, recovered, now.AddSeconds(1));
        Assert.Null(evaluator.Evaluate(rule, highAgain, now.AddSeconds(2)));
    }

    [Fact]
    public async Task MetricHistory_PersistsOnlyRealValuesAndCleansByRetention()
    {
        var path = Path.Combine(Path.GetTempPath(), $"monitorhub-{Guid.NewGuid():N}.db");
        try
        {
            var store = new MetricHistoryStore($"Data Source={path}");
            await store.InitializeAsync();
            var now = DateTimeOffset.UtcNow;
            await store.AddAsync([
                MetricAt(41.5, MetricStatus.Available, now),
                MetricAt(null, MetricStatus.Unsupported, now.AddSeconds(1))]);
            var values = await store.ReadAsync("test-device", "CPU temp", now.AddHours(-1));
            Assert.Equal(2, values.Count);
            Assert.Equal(41.5, values[0].Value);
            Assert.Null(values[1].Value);
            Assert.Equal(MetricStatus.Unsupported, values[1].Status);
            Assert.Equal(1, await store.CleanupAsync(TimeSpan.FromMilliseconds(1500), now.AddSeconds(2)));
        }
        finally { SqliteConnection.ClearAllPools(); if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public async Task DashboardLayout_StoresUserWidgetVisibility()
    {
        var path = Path.Combine(Path.GetTempPath(), $"monitorhub-{Guid.NewGuid():N}.db");
        try
        {
            var history = new MetricHistoryStore($"Data Source={path}"); await history.InitializeAsync();
            var layout = new DashboardLayoutStore($"Data Source={path}");
            Assert.Equal(6, (await layout.ListAsync()).Count);
            await layout.SetEnabledAsync("cpu", false);
            Assert.False((await layout.ListAsync()).Single(item => item.Id == "cpu").Enabled);
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => layout.SetEnabledAsync("unknown", false));
        }
        finally { SqliteConnection.ClearAllPools(); if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public async Task AlertRuleStore_PersistsRulesRecoveryAndAcknowledgement()
    {
        var path = Path.Combine(Path.GetTempPath(), $"monitorhub-{Guid.NewGuid():N}.db");
        try
        {
            var history = new MetricHistoryStore($"Data Source={path}"); await history.InitializeAsync();
            var store = new AlertRuleStore($"Data Source={path}");
            var rule = new AlertRule("rule-1", "Hot CPU", "CPU temp", AlertOperator.GreaterThan, 80, AlertSeverity.Critical, TimeSpan.FromMinutes(1), 5);
            await store.SaveRuleAsync(rule);
            Assert.Equal(rule, Assert.Single(await store.ListRulesAsync()));
            var now = DateTimeOffset.UtcNow;
            await store.RecordTransitionAsync(rule, new AlertTransition(rule.Id, true, rule.Severity, "threshold crossed", now));
            var alert = Assert.Single(await store.ListEventsAsync());
            await store.AcknowledgeAsync(alert.Id, now.AddSeconds(1));
            await store.RecordTransitionAsync(rule, new AlertTransition(rule.Id, false, rule.Severity, "recovered", now.AddSeconds(2)));
            var saved = Assert.Single(await store.ListEventsAsync());
            Assert.NotNull(saved.RecoveredUtc);
            Assert.NotNull(saved.AcknowledgedUtc);
        }
        finally { SqliteConnection.ClearAllPools(); if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public async Task SnmpProbe_RejectsMissingCredentialsBeforeSendingNetworkTraffic()
    {
        var probe = new SnmpProbe();
        await Assert.ThrowsAsync<ArgumentException>(() => probe.TestAsync(new SnmpTarget(System.Net.IPAddress.Loopback, 161, SnmpProtocol.V2c), TimeSpan.FromSeconds(1)));
        await Assert.ThrowsAsync<ArgumentException>(() => probe.TestAsync(new SnmpTarget(System.Net.IPAddress.Loopback, 161, SnmpProtocol.V3, UserName: "placeholder", SecurityLevel: SnmpSecurityLevel.AuthPriv, AuthenticationPassword: "short", PrivacyPassword: "short"), TimeSpan.FromSeconds(1)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => probe.TestAsync(new SnmpTarget(System.Net.IPAddress.Loopback, 0, SnmpProtocol.V2c), TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public async Task MetricHistoryStore_PersistsBoundedRetentionPreference()
    {
        var path = Path.Combine(Path.GetTempPath(), $"monitorhub-{Guid.NewGuid():N}.db");
        try
        {
            var store = new MetricHistoryStore($"Data Source={path}"); await store.InitializeAsync();
            Assert.Equal(30, await store.GetRetentionDaysAsync());
            await store.SetRetentionDaysAsync(90);
            Assert.Equal(90, await store.GetRetentionDaysAsync());
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.SetRetentionDaysAsync(0));
        }
        finally { SqliteConnection.ClearAllPools(); if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public async Task SnmpProfileStore_RequiresLiteralAddressAndKeepsCredentialBlobOpaque()
    {
        var path = Path.Combine(Path.GetTempPath(), $"monitorhub-{Guid.NewGuid():N}.db");
        try
        {
            var history = new MetricHistoryStore($"Data Source={path}"); await history.InitializeAsync();
            var store = new SnmpProfileStore($"Data Source={path}");
            var protectedBlob = new byte[] { 0x01, 0x02, 0x03, 0x04 };
            var profile = new ProtectedSnmpProfile("test-profile", "192.0.2.20", 161, "SNMPv3", protectedBlob, DateTimeOffset.UtcNow);
            await store.SaveAsync(profile);
            var saved = Assert.Single(await store.ListAsync());
            Assert.Equal(protectedBlob, saved.ProtectedProfile);
            await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(profile with { Host = "router.invalid" }));
            await store.DeleteAsync(profile.Id);
            Assert.Empty(await store.ListAsync());
        }
        finally { SqliteConnection.ClearAllPools(); if (File.Exists(path)) File.Delete(path); }
    }

    private static Metric MetricAt(double? value, MetricStatus status, DateTimeOffset at) =>
        new("test-device", "CPU temp", "cpu", value, "°C", status, at, "placeholder-provider");
}
