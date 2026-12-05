using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

using MonitorHub.Core.Persistence;
using MonitorHub.Core.Preferences;
using MonitorHub.Core.Monitoring;

namespace MonitorHub_App;

/// <summary>
/// Provides application-specific behavior to supplement the default Application class.
/// </summary>
public partial class App : Application
{
    public static IThemePreferencesStore ThemePreferencesStore { get; private set; } = null!;
    public static MetricHistoryStore MetricHistoryStore { get; private set; } = null!;
    public static SnmpProfileStore SnmpProfileStore { get; private set; } = null!;
    public static AlertRuleStore AlertRuleStore { get; private set; } = null!;
    public static DashboardLayoutStore DashboardLayoutStore { get; private set; } = null!;
    public static AlertEvaluator AlertEvaluator { get; } = new();
    public static DateTimeOffset LastLocalHistoryCleanupUtc { get; set; } = DateTimeOffset.MinValue;
    public static bool ServiceRetentionSynchronized { get; set; }
    public static ThemePreferences ThemePreferences { get; private set; } = new();
    /// <summary>
    /// The main application window. Use <c>App.Window</c> from any class that needs
    /// the window reference (for dialogs, pickers, interop, etc.).
    /// </summary>
    public static Window Window { get; private set; } = null!;

    /// <summary>
    /// The UI thread dispatcher. Use <c>App.DispatcherQueue</c> to marshal calls
    /// to the UI thread. Fully qualified to avoid CS0104 ambiguity with
    /// <see cref="Windows.System.DispatcherQueue"/>.
    /// </summary>
    public static Microsoft.UI.Dispatching.DispatcherQueue DispatcherQueue { get; private set; } = null!;

    /// <summary>
    /// The native window handle (HWND). Use for file pickers,
    /// <c>DataTransferManager</c>, and any WinRT interop that requires
    /// <c>InitializeWithWindow</c>.
    /// </summary>
    public static nint WindowHandle =>
        WinRT.Interop.WindowNative.GetWindowHandle(Window);

    /// <summary>
    /// Initializes the singleton application object.
    /// </summary>
    public App()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Invoked when the application is launched.
    /// </summary>
    /// <param name="args">Details about the launch request and process.</param>
    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        var appDataPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MonitorHub");
        ThemePreferencesStore = new SqliteThemePreferencesStore(Path.Combine(appDataPath, "monitorhub.db"));
        Directory.CreateDirectory(appDataPath);
        MetricHistoryStore = new MetricHistoryStore($"Data Source={Path.Combine(appDataPath, "monitorhub.db")}");
        MetricHistoryStore.InitializeAsync().GetAwaiter().GetResult();
        SnmpProfileStore = new SnmpProfileStore($"Data Source={Path.Combine(appDataPath, "monitorhub.db")}");
        AlertRuleStore = new AlertRuleStore($"Data Source={Path.Combine(appDataPath, "monitorhub.db")}");
        DashboardLayoutStore = new DashboardLayoutStore($"Data Source={Path.Combine(appDataPath, "monitorhub.db")}");
        ThemePreferences = ThemePreferencesStore.Load();
        Window = new MainWindow();
        DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        Window.Activate();
    }

    public static void ApplyTheme(bool enabled)
    {
        ThemePreferences = new ThemePreferences(enabled);
        if (Window.Content is FrameworkElement root)
        {
            root.RequestedTheme = enabled ? ElementTheme.Dark : ElementTheme.Light;
        }
    }
}
