using MonitorHub.Engine;
using MonitorHub.WindowsProviders;
using MonitorHub.Core.Persistence;

var dataDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "MonitorHub");
Directory.CreateDirectory(dataDirectory);
var connectionString = $"Data Source={Path.Combine(dataDirectory, "monitoring.db")};Cache=Shared";
var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService(options => options.ServiceName = "MonitorHub Monitoring Engine");
builder.Services.AddSingleton<LocalWindowsMetricProvider>();
builder.Services.AddSingleton(new MetricHistoryStore(connectionString));
builder.Services.AddSingleton(new AlertRuleStore(connectionString));
builder.Services.AddHostedService<MonitoringWorker>();
builder.Services.AddHostedService<IpcServer>();
await builder.Build().RunAsync();
