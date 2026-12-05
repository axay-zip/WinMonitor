using System.Runtime.InteropServices;
using LibreHardwareMonitor.Hardware;
using MonitorHub.Core.Monitoring;

namespace MonitorHub.WindowsProviders;

/// <summary>Reads OS counters and sensors exposed by LibreHardwareMonitor. Missing sensors remain explicitly unavailable.</summary>
public sealed class LocalWindowsMetricProvider : IMetricProvider, IDisposable
{
    private readonly Computer computer = new()
    {
        IsCpuEnabled = true,
        IsGpuEnabled = true,
        IsMemoryEnabled = true,
        IsStorageEnabled = true,
        IsMotherboardEnabled = true,
        IsControllerEnabled = true
    };
    private ulong previousIdle;
    private ulong previousKernel;
    private ulong previousUser;
    private bool hasCpuSample;
    private bool hardwareOpen;

    public string ProviderId => "windows-local";

    public Task<IReadOnlyList<Metric>> CollectAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var now = DateTimeOffset.UtcNow;
        var results = new List<Metric>();
        var deviceId = Environment.MachineName;
        AddCpuUsage(results, deviceId, now);
        AddMemory(results, deviceId, now);
        AddStorage(results, deviceId, now);
        try
        {
            if (!hardwareOpen) { computer.Open(); hardwareOpen = true; }
            foreach (var hardware in computer.Hardware) CollectHardware(hardware, results, deviceId, now);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            results.Add(new Metric(deviceId, "Hardware sensors", "hardware", null, "", MetricStatus.Unavailable, now, ProviderId, ex.GetType().Name));
        }
        return Task.FromResult<IReadOnlyList<Metric>>(results);
    }

    private void CollectHardware(IHardware hardware, List<Metric> metrics, string deviceId, DateTimeOffset now)
    {
        hardware.Update();
        var category = hardware.HardwareType.ToString();
        foreach (var sensor in hardware.Sensors)
        {
            var value = sensor.Value;
            var status = value.HasValue && float.IsFinite(value.Value) ? MetricStatus.Available : MetricStatus.Unsupported;
            metrics.Add(new Metric(deviceId, $"{hardware.Name} / {sensor.Name}", category, status == MetricStatus.Available ? value!.Value : null,
                UnitFor(sensor.SensorType), status, now, "LibreHardwareMonitor", status == MetricStatus.Unsupported ? "Sensor not exposed by this hardware or provider." : null));
        }
        foreach (var child in hardware.SubHardware) CollectHardware(child, metrics, deviceId, now);
    }

    private void AddCpuUsage(List<Metric> metrics, string deviceId, DateTimeOffset now)
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user))
        {
            metrics.Add(new Metric(deviceId, "CPU utilization", "cpu", null, "%", MetricStatus.Unavailable, now, "Windows GetSystemTimes"));
            return;
        }
        var idleValue = ToUInt64(idle); var kernelValue = ToUInt64(kernel); var userValue = ToUInt64(user);
        if (!hasCpuSample)
        {
            previousIdle = idleValue; previousKernel = kernelValue; previousUser = userValue; hasCpuSample = true;
            metrics.Add(new Metric(deviceId, "CPU utilization", "cpu", null, "%", MetricStatus.Unavailable, now, "Windows GetSystemTimes", "Waiting for a second sample."));
            return;
        }
        var total = (kernelValue - previousKernel) + (userValue - previousUser);
        var idleDelta = idleValue - previousIdle;
        previousIdle = idleValue; previousKernel = kernelValue; previousUser = userValue;
        metrics.Add(new Metric(deviceId, "CPU utilization", "cpu", total == 0 ? null : Math.Clamp(100d * (total - idleDelta) / total, 0, 100), "%",
            total == 0 ? MetricStatus.Unavailable : MetricStatus.Available, now, "Windows GetSystemTimes"));
    }

    private static void AddMemory(List<Metric> metrics, string deviceId, DateTimeOffset now)
    {
        var memory = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref memory))
        {
            metrics.Add(new Metric(deviceId, "Memory used", "memory", null, "bytes", MetricStatus.Unavailable, now, "GlobalMemoryStatusEx"));
            return;
        }
        var used = memory.TotalPhysical - memory.AvailablePhysical;
        metrics.Add(new Metric(deviceId, "Memory used", "memory", used, "bytes", MetricStatus.Available, now, "GlobalMemoryStatusEx"));
        metrics.Add(new Metric(deviceId, "Memory available", "memory", memory.AvailablePhysical, "bytes", MetricStatus.Available, now, "GlobalMemoryStatusEx"));
        metrics.Add(new Metric(deviceId, "Memory utilization", "memory", memory.TotalPhysical == 0 ? null : used * 100d / memory.TotalPhysical, "%", MetricStatus.Available, now, "GlobalMemoryStatusEx"));
        metrics.Add(new Metric(deviceId, "Virtual memory used", "memory", memory.TotalPageFile - memory.AvailablePageFile, "bytes", MetricStatus.Available, now, "GlobalMemoryStatusEx"));
    }

    private static void AddStorage(List<Metric> metrics, string deviceId, DateTimeOffset now)
    {
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed))
        {
            try
            {
                metrics.Add(new Metric(deviceId, $"Storage {drive.Name.TrimEnd('\\')}", "storage", drive.TotalSize == 0 ? null : 100d * (drive.TotalSize - drive.AvailableFreeSpace) / drive.TotalSize, "%", MetricStatus.Available, now, "DriveInfo"));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static string UnitFor(SensorType type) => type switch
    {
        SensorType.Temperature => "°C", SensorType.Load => "%", SensorType.Clock => "MHz", SensorType.Power => "W",
        SensorType.Fan => "RPM", SensorType.Voltage => "V", SensorType.Data => "GB", SensorType.SmallData => "MB", _ => ""
    };

    private static ulong ToUInt64(System.Runtime.InteropServices.ComTypes.FILETIME value) => ((ulong)(uint)value.dwHighDateTime << 32) | (uint)value.dwLowDateTime;
    public void Dispose() { if (hardwareOpen) { computer.Close(); hardwareOpen = false; } }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)] private struct MemoryStatusEx
    {
        public uint Length, MemoryLoad; public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile, TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
    }
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetSystemTimes(out System.Runtime.InteropServices.ComTypes.FILETIME idle, out System.Runtime.InteropServices.ComTypes.FILETIME kernel, out System.Runtime.InteropServices.ComTypes.FILETIME user);
}
