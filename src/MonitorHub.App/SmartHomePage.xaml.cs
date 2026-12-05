using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MonitorHub.Core.Integrations;

namespace MonitorHub_App;

public sealed partial class SmartHomePage : Page
{
    private readonly HashSet<string> selected = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<HomeAssistantEntity> discovered = [];

    public SmartHomePage() => InitializeComponent();

    private async void OnDiscover(object sender, RoutedEventArgs e)
    {
        DiscoverButton.IsEnabled = false;
        try
        {
            using var provider = CreateProvider([]);
            discovered = await provider.DiscoverAsync();
            selected.Clear();
            EntityList.ItemsSource = discovered;
            SmartHomeStatus.Text = $"Found {discovered.Count} entities. Nothing is collected until you select entities and choose Poll selected.";
            PollButton.IsEnabled = false;
        }
        catch (ArgumentException ex) { SmartHomeStatus.Text = ex.Message; }
        catch (Exception ex)
        {
            App.WriteDiagnostic($"Home Assistant discovery failed: {ex.GetType().Name}");
            SmartHomeStatus.Text = $"Could not discover entities ({ex.GetType().Name}). Check the URL, token and network connection.";
        }
        finally { DiscoverButton.IsEnabled = true; }
    }

    private void OnEntityToggled(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox box || box.Tag is not string id) return;
        if (box.IsChecked == true) selected.Add(id); else selected.Remove(id);
        PollButton.IsEnabled = selected.Count > 0;
    }

    private async void OnPoll(object sender, RoutedEventArgs e)
    {
        if (selected.Count == 0) return;
        PollButton.IsEnabled = false;
        try
        {
            using var provider = CreateProvider(selected);
            var metrics = await provider.CollectAsync(CancellationToken.None);
            if (metrics.Count > 0) await App.MetricHistoryStore.AddAsync(metrics);
            SmartHomeStatus.Text = $"Polled {metrics.Count} selected entities and stored their results at {DateTimeOffset.Now:t}. Only selected entities were saved.";
        }
        catch (ArgumentException ex) { SmartHomeStatus.Text = ex.Message; }
        catch (Exception ex)
        {
            App.WriteDiagnostic($"Home Assistant poll failed: {ex.GetType().Name}");
            SmartHomeStatus.Text = $"Could not poll selected entities ({ex.GetType().Name}).";
        }
        finally { PollButton.IsEnabled = selected.Count > 0; }
    }

    private HomeAssistantProvider CreateProvider(IEnumerable<string> entityIds)
    {
        if (!Uri.TryCreate(UrlBox.Text.Trim(), UriKind.Absolute, out var uri)) throw new ArgumentException("Enter a valid Home Assistant base URL.");
        return new HomeAssistantProvider(uri, TokenBox.Password, entityIds);
    }
}
