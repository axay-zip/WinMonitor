using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;

namespace MonitorHub.Setup;

public partial class MainWindow : Window
{
    private const string ProductName = "MonitorHub";
    private const string ServiceName = "MonitorHub.Engine";
    private const string UninstallKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\MonitorHub";
    private const string PayloadResourceName = "MonitorHub.Setup.Payload.zip";
    private static readonly string DefaultInstallRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), ProductName);
    private string _installRoot = DefaultInstallRoot;
    private static readonly string DataRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), ProductName);
    private bool _working;

    public MainWindow()
    {
        InitializeComponent();
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        var existing = GetExistingInstallRoot();
        if (existing is not null)
        {
            // Upgrades stay in place so the old copy is never left behind.
            _installRoot = existing;
            BrowseButton.IsEnabled = false;
            BrowseButton.ToolTip = "MonitorHub is already installed here. Uninstall it first to choose another location.";
        }
        InstallPathText.Text = _installRoot;

        var compatibility = GetCompatibilityError()
            ?? (Assembly.GetExecutingAssembly().GetManifestResourceInfo(PayloadResourceName) is null
                ? "This setup package is incomplete: the MonitorHub application files are missing. Rebuild it with dotnet publish."
                : null);
        if (compatibility is not null)
        {
            InstallButton.IsEnabled = false;
            StatusText.Text = compatibility;
            StatusText.Foreground = System.Windows.Media.Brushes.Firebrick;
        }
    }

    private static string? GetCompatibilityError()
    {
        if (!OperatingSystem.IsWindows()) return "MonitorHub Setup runs on 64-bit Windows 10 build 17763 or later.";
        if (!Environment.Is64BitOperatingSystem) return "This installer requires 64-bit Windows.";
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var text = key?.GetValue("CurrentBuildNumber")?.ToString();
            return int.TryParse(text, out var build) && build >= 17763
                ? null
                : "MonitorHub requires 64-bit Windows 10 build 17763 or later. Setup did not make any changes.";
        }
        catch (Exception ex)
        {
            return $"Windows compatibility could not be verified: {ex.Message}";
        }
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (_working) return;
        var compatibility = GetCompatibilityError() ?? GetInstallRootError(_installRoot);
        if (compatibility is not null)
        {
            StatusText.Text = compatibility;
            return;
        }
        _working = true;
        InstallButton.IsEnabled = false;
        var browseWasEnabled = BrowseButton.IsEnabled;
        BrowseButton.IsEnabled = false;
        RestorePointCheck.IsEnabled = false;
        InstallProgress.Visibility = Visibility.Visible;
        InstallProgress.IsIndeterminate = true;
        try
        {
            var wantsRestorePoint = RestorePointCheck.IsChecked == true;
            var installRoot = _installRoot;
            var result = await Task.Run(() => Install(installRoot, wantsRestorePoint, SetStatus));
            InstallProgress.IsIndeterminate = false;
            InstallProgress.Value = 100;
            StatusText.Text = result.Message;
            if (result.Success)
            {
                InstallButton.Content = "Installed";
                InstallButton.IsEnabled = false;
                var open = MessageBox.Show(this, "MonitorHub is installed. Open it now?", "MonitorHub Setup", MessageBoxButton.YesNo, MessageBoxImage.Information);
                if (open == MessageBoxResult.Yes)
                    Process.Start(new ProcessStartInfo(Path.Combine(installRoot, "MonitorHub.App.exe")) { UseShellExecute = true });
            }
            else
            {
                MessageBox.Show(this, result.Message, "MonitorHub Setup", MessageBoxButton.OK, MessageBoxImage.Error);
                InstallButton.IsEnabled = true;
                BrowseButton.IsEnabled = browseWasEnabled;
            }
        }
        catch (Exception ex)
        {
            StatusText.Text = "Installation did not complete.";
            MessageBox.Show(this, $"Installation failed. No credentials were written to disk.\n\n{ex.Message}", "MonitorHub Setup", MessageBoxButton.OK, MessageBoxImage.Error);
            InstallButton.IsEnabled = true;
            BrowseButton.IsEnabled = browseWasEnabled;
        }
        finally
        {
            RestorePointCheck.IsEnabled = true;
            _working = false;
        }
    }

    private void SetStatus(string text) => Dispatcher.Invoke(() => StatusText.Text = text);

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        if (_working) return;
        var dialog = new OpenFolderDialog
        {
            Title = "Choose where to install MonitorHub",
            InitialDirectory = Directory.Exists(Path.GetDirectoryName(_installRoot)) ? Path.GetDirectoryName(_installRoot) : null
        };
        if (dialog.ShowDialog(this) != true) return;

        // Always install into a dedicated MonitorHub folder: uninstall removes the whole folder.
        var selected = Path.GetFullPath(dialog.FolderName);
        var candidate = string.Equals(Path.GetFileName(selected.TrimEnd(Path.DirectorySeparatorChar)), ProductName, StringComparison.OrdinalIgnoreCase)
            ? selected.TrimEnd(Path.DirectorySeparatorChar)
            : Path.Combine(selected, ProductName);
        var error = GetInstallRootError(candidate);
        if (error is not null)
        {
            MessageBox.Show(this, error, "MonitorHub Setup", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        _installRoot = candidate;
        InstallPathText.Text = candidate;
        StatusText.Text = "Ready to install";
    }

    private static string? GetExistingInstallRoot()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(UninstallKeyPath);
            var location = key?.GetValue("InstallLocation") as string;
            return !string.IsNullOrWhiteSpace(location) && Path.IsPathFullyQualified(location) ? location : null;
        }
        catch (Exception) { return null; }
    }

    private static string? GetInstallRootError(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal))
            return "Choose a folder on a local drive.";
        var root = Path.GetPathRoot(path);
        if (root is null || string.Equals(path.TrimEnd(Path.DirectorySeparatorChar), root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            return "Choose a folder, not the root of a drive.";
        try
        {
            if (new DriveInfo(root).DriveType != DriveType.Fixed) return "Choose a folder on a fixed local drive. Removable and network drives are not supported for the monitoring service.";
        }
        catch (Exception) { return "The selected drive is not available."; }
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (path.StartsWith(windows + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return "MonitorHub cannot be installed inside the Windows folder.";
        if (Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any() && !File.Exists(Path.Combine(path, "MonitorHub.App.exe")))
            return $"{path} already contains other files. Choose an empty folder or a new location.";
        return null;
    }

    private static (bool Success, string Message) Install(string installRoot, bool createRestorePoint, Action<string> report)
    {
        string? restoreNotice = null;
        if (createRestorePoint)
        {
            report("Requesting a Windows restore point…");
            restoreNotice = TryCreateRestorePoint()
                ? "A Windows restore point was created. "
                : "Windows could not create a restore point (System Protection may be disabled). Setup continued. ";
        }

        report("Preparing MonitorHub files…");
        var staging = Path.Combine(Path.GetTempPath(), $"MonitorHub-Setup-{Guid.NewGuid():N}");
        try
        {
            using (var archiveStream = Assembly.GetExecutingAssembly().GetManifestResourceStream(PayloadResourceName)
                ?? throw new InvalidOperationException("The application payload is missing from this setup package."))
            {
                using (var archive = new ZipArchive(archiveStream, ZipArchiveMode.Read, leaveOpen: true))
                {
                    foreach (var entry in archive.Entries)
                    {
                        var destination = Path.GetFullPath(Path.Combine(staging, entry.FullName));
                        if (!destination.StartsWith(Path.GetFullPath(staging) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("The setup payload contains an invalid path.");
                    }
                }
                Directory.CreateDirectory(staging);
                archiveStream.Position = 0;
                ZipFile.ExtractToDirectory(archiveStream, staging);
            }

            report("Stopping any existing MonitorHub service…");
            RunSc("stop", ServiceName, allowFailure: true);
            RunSc("delete", ServiceName, allowFailure: true);
            WaitForServiceRemoval(TimeSpan.FromSeconds(8));

            report("Installing desktop app and monitoring engine…");
            Directory.CreateDirectory(installRoot);
            // The folder holds a service binary started by Windows, so only administrators and SYSTEM may change it,
            // even when the user picked a location outside Program Files. SIDs keep this independent of the Windows language.
            RunTool("icacls.exe", [installRoot, "/inheritance:r", "/grant:r", "*S-1-5-32-544:(OI)(CI)F", "*S-1-5-18:(OI)(CI)F",
                "*S-1-5-32-545:(OI)(CI)RX", "*S-1-5-19:(OI)(CI)RX", "/C"], allowFailure: false);
            CopyTree(Path.Combine(staging, "App"), installRoot);
            var engineRoot = Path.Combine(installRoot, "Engine");
            Directory.CreateDirectory(engineRoot);
            CopyTree(Path.Combine(staging, "Engine"), engineRoot);
            Directory.CreateDirectory(DataRoot);
            RunTool("icacls.exe", [DataRoot, "/grant", "*S-1-5-19:(OI)(CI)M", "/T", "/C"], allowFailure: false);

            report("Registering the monitoring service…");
            RunSc("create", ServiceName, "binPath=", $"\"{Path.Combine(engineRoot, "MonitorHub.Engine.exe")}\"", "start=", "auto", "obj=", @"NT AUTHORITY\LocalService", allowFailure: false);
            RunSc("description", ServiceName, "Collects MonitorHub metrics in the background.", allowFailure: true);
            RunSc("failure", ServiceName, "reset=", "86400", "actions=", "restart/5000/restart/15000/restart/30000", allowFailure: true);
            RunSc("start", ServiceName, allowFailure: false);

            report("Creating Start Menu shortcut…");
            CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "MonitorHub.lnk"), Path.Combine(installRoot, "MonitorHub.App.exe"), installRoot);
            RegisterUninstaller(installRoot, Path.Combine(installRoot, "Uninstall-MonitorHub.cmd"));
            report("MonitorHub is ready.");
            return (true, (restoreNotice ?? string.Empty) + "MonitorHub installed successfully. The monitoring service is running in the background.");
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); } catch { }
        }
    }

    private static bool TryCreateRestorePoint()
    {
        var powershell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "WindowsPowerShell", "v1.0", "powershell.exe");
        if (!File.Exists(powershell)) return false;
        var start = new ProcessStartInfo(powershell)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add("-NoLogo");
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-NonInteractive");
        start.ArgumentList.Add("-ExecutionPolicy");
        start.ArgumentList.Add("Bypass");
        start.ArgumentList.Add("-Command");
        start.ArgumentList.Add("$ErrorActionPreference='Stop'; Checkpoint-Computer -Description 'MonitorHub installation' -RestorePointType 'APPLICATION_INSTALL'");
        using var process = Process.Start(start);
        if (process is null) return false;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(60000)) { try { process.Kill(true); } catch { } return false; }
        Task.WaitAll(output, error);
        return process.ExitCode == 0;
    }

    private static void CopyTree(string source, string destination)
    {
        if (!Directory.Exists(source)) throw new DirectoryNotFoundException($"Setup payload folder is missing: {source}");
        foreach (var dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, dir)));
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }

    private static void RunSc(params string[] arguments) => RunSc(arguments, allowFailure: false);
    private static void RunSc(string action, string service, bool allowFailure) => RunSc([action, service], allowFailure);
    private static void RunSc(string action, string service, string a, string b, string c, string d, string e, string f, bool allowFailure) => RunSc([action, service, a, b, c, d, e, f], allowFailure);
    private static void RunSc(string action, string service, string a, string b, string c, string d, bool allowFailure) => RunSc([action, service, a, b, c, d], allowFailure);
    private static void RunSc(string action, string service, string description, bool allowFailure) => RunSc([action, service, description], allowFailure);
    private static void RunSc(string[] arguments, bool allowFailure)
    {
        var result = RunTool("sc.exe", arguments, allowFailure);
        if (!allowFailure && result.ExitCode != 0) throw new InvalidOperationException($"Windows service command failed: {result.Output.Trim()}");
    }

    private static (int ExitCode, string Output) RunTool(string file, IEnumerable<string> arguments, bool allowFailure)
    {
        // Setup runs as administrator, often from Downloads. A bare name would let Windows start a planted
        // sc.exe or icacls.exe from the setup's own folder, so always use the copy in System32.
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, file)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {file}.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(30000)) { process.Kill(true); throw new TimeoutException($"{file} timed out."); }
        Task.WaitAll(stdout, stderr);
        var output = stdout.Result + stderr.Result;
        if (!allowFailure && process.ExitCode != 0) throw new InvalidOperationException(output.Trim());
        return (process.ExitCode, output);
    }

    private static void WaitForServiceRemoval(TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until)
        {
            var query = RunTool("sc.exe", ["query", ServiceName], allowFailure: true);
            if (query.ExitCode != 0) return;
            Thread.Sleep(300);
        }
        throw new TimeoutException("The previous MonitorHub service is still shutting down. Try again in a few seconds.");
    }

    private static void CreateShortcut(string shortcutPath, string targetPath, string workingDirectory)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(shortcutPath)!);
        var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Windows shortcut support is unavailable.");
        dynamic shell = Activator.CreateInstance(shellType)!;
        dynamic shortcut = shell.CreateShortcut(shortcutPath);
        shortcut.TargetPath = targetPath;
        shortcut.WorkingDirectory = workingDirectory;
        shortcut.Description = "Monitor devices with MonitorHub";
        shortcut.Save();
        System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shortcut);
        System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
    }

    private static void RegisterUninstaller(string installRoot, string uninstallPath)
    {
        using var key = Registry.LocalMachine.CreateSubKey(UninstallKeyPath, writable: true);
        key.SetValue("DisplayName", ProductName);
        key.SetValue("DisplayVersion", "0.2.2");
        key.SetValue("Publisher", "MonitorHub contributors");
        key.SetValue("InstallLocation", installRoot);
        key.SetValue("UninstallString", $"\"{uninstallPath}\"");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) { if (!_working) Close(); }
}
