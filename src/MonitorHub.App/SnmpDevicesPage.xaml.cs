using System.Collections.ObjectModel;
using System.Net;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MonitorHub.Core.Monitoring;
using MonitorHub.Core.Persistence;
using MonitorHub.WindowsProviders;

namespace MonitorHub_App;

public sealed partial class SnmpDevicesPage : Page
{
    private readonly SnmpProbe probe = new();
    private readonly DpapiSecretProtector protector = new();
    public ObservableCollection<SnmpProfileSummary> Profiles { get; } = [];
    public SnmpDevicesPage() { InitializeComponent(); ProfilesList.ItemsSource = Profiles; }

    private async void OnLoaded(object sender, RoutedEventArgs e) => await LoadProfilesAsync();
    private void OnProtocolChanged(object sender, SelectionChangedEventArgs e)
    {
        var v3 = ProtocolBox?.SelectedIndex == 1;
        if (V3Fields is not null) V3Fields.Visibility = v3 ? Visibility.Visible : Visibility.Collapsed;
        if (CommunityBox is not null) CommunityBox.Visibility = v3 ? Visibility.Collapsed : Visibility.Visible;
        if (UserBox is not null) UserBox.Visibility = v3 ? Visibility.Visible : Visibility.Collapsed;
        if (SecurityBox is not null) SecurityBox.Visibility = v3 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void OnTestAndSave(object sender, RoutedEventArgs e)
    {
        if (!IPAddress.TryParse(AddressBox.Text.Trim(), out var address) || IPAddress.IsLoopback(address) || address.IsIPv6Multicast || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
        { ResultText.Text = "Enter a valid unicast IP address for a device you are authorized to monitor."; return; }
        if (!int.TryParse(PortBox.Text, out var port) || port is < 1 or > 65535) { ResultText.Text = "Port must be between 1 and 65535."; return; }
        try
        {
            var v3 = ProtocolBox.SelectedIndex == 1;
            var target = new SnmpTarget(address, port, v3 ? SnmpProtocol.V3 : SnmpProtocol.V2c,
                CommunityBox.Password, UserBox.Text.Trim(), SecurityBox.SelectedIndex switch { 0 => SnmpSecurityLevel.NoAuthNoPriv, 1 => SnmpSecurityLevel.AuthNoPriv, _ => SnmpSecurityLevel.AuthPriv },
                AuthPasswordBox.Password, PrivacyPasswordBox.Password,
                AuthBox.SelectedIndex == 0 ? SnmpAuthentication.Sha1 : SnmpAuthentication.Sha256);
            ResultText.Text = "Testing SNMP access…";
            var result = await probe.TestAsync(target, TimeSpan.FromSeconds(4));
            if (!result.Reachable) { ResultText.Text = result.Error ?? "Device did not respond."; return; }
            var profile = new PersistedSnmpSettings(target);
            var encrypted = protector.Protect(JsonSerializer.Serialize(profile));
            var id = $"snmp-{address}-{port}";
            await App.SnmpProfileStore.SaveAsync(new ProtectedSnmpProfile(id, address.ToString(), port, v3 ? "SNMPv3" : "SNMPv2c", encrypted, DateTimeOffset.UtcNow));
            ResultText.Text = $"Connection successful · sysObjectID {result.SystemObjectId ?? "not exposed"}. Profile saved.";
            ClearSecretControls();
            await LoadProfilesAsync();
        }
        catch (ArgumentException ex) { ResultText.Text = ex.Message; }
        catch (Exception ex) { ResultText.Text = $"Unable to test/save this profile ({ex.GetType().Name})."; }
    }

    private async void OnRemoveProfile(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is string id)
        {
            try { await App.SnmpProfileStore.DeleteAsync(id); await LoadProfilesAsync(); }
            catch (Exception ex) { ResultText.Text = $"Could not remove profile ({ex.GetType().Name})."; }
        }
    }

    private async Task LoadProfilesAsync()
    {
        try
        {
            var saved = await App.SnmpProfileStore.ListAsync();
            Profiles.Clear();
            foreach (var item in saved) Profiles.Add(new SnmpProfileSummary(item.Id, item.Host, $"{item.Protocol} · port {item.Port} · credentials protected for this Windows user"));
        }
        catch (Exception ex) { ResultText.Text = $"Could not load saved profiles ({ex.GetType().Name})."; }
    }

    private async void OnClearSecrets(object sender, RoutedEventArgs e) { ClearSecretControls(); await Task.CompletedTask; }
    private void ClearSecretControls() { CommunityBox.Password = ""; AuthPasswordBox.Password = ""; PrivacyPasswordBox.Password = ""; }
}

public sealed class SnmpProfileSummary
{
    public string Id { get; set; } = "";
    public string Host { get; set; } = "";
    public string Summary { get; set; } = "";
    public SnmpProfileSummary() { }
    public SnmpProfileSummary(string id, string host, string summary) { Id = id; Host = host; Summary = summary; }
}
internal sealed record PersistedSnmpSettings(SnmpTarget Target);
