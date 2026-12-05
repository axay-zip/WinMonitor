using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;

namespace MonitorHub.WindowsProviders;

public sealed record NetworkCheckResult(string CheckType, string Target, bool Succeeded, double? ResponseMilliseconds, double? PacketLossPercent, DateTimeOffset? CertificateExpiresUtc, string? Detail);

/// <summary>Runs explicitly user-selected checks. It never discovers or scans networks.</summary>
public sealed class NetworkCheckProvider
{
    public static void ValidateHost(string host)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        if (host.Length > 253 || host.Any(char.IsControl) || host.Contains('/') || host.Contains('\\') || host.Contains('@'))
            throw new ArgumentException("Enter a host name or IP address without a URL path or credentials.", nameof(host));
    }

    public async Task<NetworkCheckResult> PingAsync(string host, int count = 4, CancellationToken cancellationToken = default)
    {
        ValidateHost(host);
        if (count is < 1 or > 10) throw new ArgumentOutOfRangeException(nameof(count));
        using var ping = new Ping();
        var responses = new List<long>(count);
        var addresses = IPAddress.TryParse(host, out var address) ? [address] : await Dns.GetHostAddressesAsync(host, cancellationToken);
        if (addresses.Length == 0) return new NetworkCheckResult("ICMP", host, false, null, 100, null, "DNS returned no addresses.");
        for (var i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var reply = await ping.SendPingAsync(addresses[0], 1000, new byte[32], new PingOptions()).WaitAsync(cancellationToken);
                if (reply.Status == IPStatus.Success) responses.Add(reply.RoundtripTime);
            }
            catch (PingException) { }
        }
        var loss = 100d * (count - responses.Count) / count;
        return new NetworkCheckResult("ICMP", host, responses.Count > 0, responses.Count == 0 ? null : responses.Average(), loss, null, responses.Count == 0 ? "No echo replies received." : null);
    }

    public async Task<NetworkCheckResult> TcpAsync(string host, int port, CancellationToken cancellationToken = default)
    {
        ValidateHost(host);
        if (port is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(port));
        var timer = Stopwatch.StartNew();
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(host, port, cancellationToken);
            return new NetworkCheckResult("TCP", $"{host}:{port}", true, timer.Elapsed.TotalMilliseconds, null, null, null);
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException)
        {
            if (ex is OperationCanceledException && cancellationToken.IsCancellationRequested) throw;
            return new NetworkCheckResult("TCP", $"{host}:{port}", false, timer.Elapsed.TotalMilliseconds, null, null, ex.GetType().Name);
        }
    }

    public async Task<NetworkCheckResult> DnsAsync(string host, CancellationToken cancellationToken = default)
    {
        ValidateHost(host);
        var timer = Stopwatch.StartNew();
        try
        {
            var addresses = await Dns.GetHostAddressesAsync(host, cancellationToken);
            return new NetworkCheckResult("DNS", host, addresses.Length > 0, timer.Elapsed.TotalMilliseconds, null, null, addresses.Length == 0 ? "No addresses returned." : string.Join(", ", addresses.Select(address => address.ToString()).Take(4)));
        }
        catch (SocketException ex) { return new NetworkCheckResult("DNS", host, false, timer.Elapsed.TotalMilliseconds, null, null, ex.SocketErrorCode.ToString()); }
    }

    public async Task<NetworkCheckResult> HttpAsync(string address, CancellationToken cancellationToken = default)
    {
        if (address.Length > 2048 || !Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || !string.IsNullOrEmpty(uri.UserInfo))
            throw new ArgumentException("Enter a valid HTTP or HTTPS URL without embedded credentials.", nameof(address));

        DateTimeOffset? expires = null;
        using var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, certificate, _, errors) =>
            {
                if (certificate is not null) expires = new X509Certificate2(certificate).NotAfter.ToUniversalTime();
                return errors == SslPolicyErrors.None;
            }
        };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8) };
        var timer = Stopwatch.StartNew();
        try
        {
            using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            return new NetworkCheckResult("HTTP", uri.GetLeftPart(UriPartial.Authority), response.IsSuccessStatusCode, timer.Elapsed.TotalMilliseconds, null, expires,
                $"HTTP {(int)response.StatusCode} {response.StatusCode}");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            return new NetworkCheckResult("HTTP", uri.GetLeftPart(UriPartial.Authority), false, timer.Elapsed.TotalMilliseconds, null, expires, ex.GetType().Name);
        }
    }
}
