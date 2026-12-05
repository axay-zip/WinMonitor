using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MonitorHub.WindowsProviders;

namespace MonitorHub_App;

public sealed partial class NetworkPage : Page
{
    private readonly NetworkCheckProvider checks = new();
    private CancellationTokenSource? activeCheck;

    public NetworkPage() => InitializeComponent();

    private void OnCheckTypeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PortBox is not null) PortBox.Visibility = CheckTypeBox.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void OnRunCheck(object sender, RoutedEventArgs e)
    {
        if (activeCheck is not null) return;
        CheckButton.IsEnabled = false;
        CheckProgress.IsActive = true;
        CheckStatus.Text = "Running user requested check…";
        activeCheck = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            var target = TargetBox.Text.Trim();
            var result = CheckTypeBox.SelectedIndex switch
            {
                0 => await checks.PingAsync(target, cancellationToken: activeCheck.Token),
                1 => await checks.TcpAsync(target, (int)PortBox.Value, activeCheck.Token),
                2 => await checks.DnsAsync(target, activeCheck.Token),
                3 => await checks.HttpAsync(target, activeCheck.Token),
                _ => throw new InvalidOperationException("Select a check type.")
            };
            ResultStatus.Text = result.Succeeded ? $"Reachable · {result.ResponseMilliseconds:0.##} ms" : "Check failed";
            var details = new List<string>();
            if (result.PacketLossPercent is double loss) details.Add($"Packet loss {loss:0.#}%");
            if (result.CertificateExpiresUtc is DateTimeOffset expiry) details.Add($"TLS certificate expires {expiry.LocalDateTime:g}");
            if (!string.IsNullOrWhiteSpace(result.Detail)) details.Add(result.Detail);
            ResultDetail.Text = $"{result.CheckType} · {result.Target}" + (details.Count == 0 ? "" : $" · {string.Join(" · ", details)}");
            CheckStatus.Text = "On-demand check complete. No recurring monitoring target was saved.";
        }
        catch (OperationCanceledException) { CheckStatus.Text = "Check timed out or was cancelled."; }
        catch (ArgumentException ex) { CheckStatus.Text = ex.Message; }
        catch (Exception ex)
        {
            App.WriteDiagnostic($"Network check failed: {ex.GetType().Name}");
            CheckStatus.Text = $"Check could not complete ({ex.GetType().Name}).";
        }
        finally
        {
            activeCheck.Dispose(); activeCheck = null;
            CheckProgress.IsActive = false; CheckButton.IsEnabled = true;
        }
    }
}
