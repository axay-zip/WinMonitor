using MonitorHub.Engine;
using MonitorHub.WindowsProviders;
using MonitorHub.Core.Persistence;

var dataDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "MonitorHub");
Directory.CreateDirectory(dataDirectory);
var connectionString = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
{
    DataSource = Path.Combine(dataDirectory, "monitoring.db"),
    Cache = Microsoft.Data.Sqlite.SqliteCacheMode.Shared,
    Pooling = true,
    DefaultTimeout = 5
}.ToString();
var builder = Host.CreateApplicationBuilder(args);
// This name is shared with the native MonitorHub setup service registration.
builder.Services.AddWindowsService(options => options.ServiceName = "MonitorHub.Engine");
builder.Services.AddSingleton<LocalWindowsMetricProvider>();
builder.Services.AddSingleton(new MetricHistoryStore(connectionString));
builder.Services.AddSingleton(new AlertRuleStore(connectionString));
builder.Services.AddHostedService<MonitoringWorker>();
builder.Services.AddHostedService<IpcServer>();
await builder.Build().RunAsync();
