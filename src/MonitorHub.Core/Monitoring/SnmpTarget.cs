using System.Net;
using Lextm.SharpSnmpLib;
using Lextm.SharpSnmpLib.Messaging;
using Lextm.SharpSnmpLib.Security;

namespace MonitorHub.Core.Monitoring;

public enum SnmpProtocol { V2c, V3 }
public enum SnmpSecurityLevel { NoAuthNoPriv, AuthNoPriv, AuthPriv }
public enum SnmpAuthentication { Sha1, Sha256 }
public enum SnmpPrivacy { Aes128 }

/// <summary>Ephemeral SNMP target; callers must not persist secret fields without DPAPI protection.</summary>
public sealed record SnmpTarget(
    IPAddress Address, int Port, SnmpProtocol Protocol, string Community = "",
    string UserName = "", SnmpSecurityLevel SecurityLevel = SnmpSecurityLevel.AuthPriv,
    string AuthenticationPassword = "", string PrivacyPassword = "",
    SnmpAuthentication Authentication = SnmpAuthentication.Sha256,
    SnmpPrivacy Privacy = SnmpPrivacy.Aes128, string ContextName = "");

public sealed record SnmpProbeResult(bool Reachable, string? SystemObjectId, string? Error);

public sealed class SnmpProbe
{
    public async Task<SnmpProbeResult> TestAsync(SnmpTarget target, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.Port is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(target.Port));
        if (timeout <= TimeSpan.Zero || timeout > TimeSpan.FromSeconds(30)) throw new ArgumentOutOfRangeException(nameof(timeout));
        if (target.Protocol == SnmpProtocol.V2c) ValidateV2(target); else ValidateV3(target);
        cancellationToken.ThrowIfCancellationRequested();
        var endpoint = new IPEndPoint(target.Address, target.Port);
        var variables = new List<Variable> { new(new ObjectIdentifier("1.3.6.1.2.1.1.2.0")) };
        try
        {
            IList<Variable> response;
            if (target.Protocol == SnmpProtocol.V2c)
            {
                response = await Messenger.GetAsync(VersionCode.V2, endpoint, new OctetString(target.Community), variables, cancellationToken)
                    .WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var auth = target.SecurityLevel == SnmpSecurityLevel.NoAuthNoPriv ? DefaultAuthenticationProvider.Instance : CreateAuthentication(target);
                IPrivacyProvider privacy = target.SecurityLevel == SnmpSecurityLevel.AuthPriv
                    ? new AESPrivacyProvider(new OctetString(target.PrivacyPassword), auth)
                    : new DefaultPrivacyProvider(auth);
                var discovery = Messenger.GetNextDiscovery(SnmpType.GetRequestPdu);
                var report = await Task.Run(() => discovery.GetResponse((int)timeout.TotalMilliseconds, endpoint), cancellationToken).ConfigureAwait(false);
                var request = new GetRequestMessage(VersionCode.V3, Messenger.NextMessageId, Messenger.NextRequestId,
                    new OctetString(target.UserName), new OctetString(target.ContextName), variables, privacy, Messenger.MaxMessageSize, report);
                var reply = await Task.Run(() => request.GetResponse((int)timeout.TotalMilliseconds, endpoint), cancellationToken)
                    .WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
                response = reply.Pdu().Variables;
            }
            cancellationToken.ThrowIfCancellationRequested();
            var oid = response.FirstOrDefault()?.Data?.ToString();
            return new SnmpProbeResult(true, oid, null);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Do not put target credential material in diagnostics.
            return new SnmpProbeResult(false, null, ex is System.TimeoutException or Lextm.SharpSnmpLib.Messaging.TimeoutException ? "Timed out." : "SNMP request failed; verify address, version, credentials, and device access policy.");
        }
    }

    private static void ValidateV2(SnmpTarget target)
    {
        if (string.IsNullOrWhiteSpace(target.Community)) throw new ArgumentException("SNMPv2c community is required.", nameof(target));
    }

    private static void ValidateV3(SnmpTarget target)
    {
        if (string.IsNullOrWhiteSpace(target.UserName)) throw new ArgumentException("SNMPv3 username is required.", nameof(target));
        if (target.SecurityLevel != SnmpSecurityLevel.NoAuthNoPriv && target.AuthenticationPassword.Length < 8)
            throw new ArgumentException("SNMPv3 authentication passphrase must be at least 8 characters.", nameof(target));
        if (target.SecurityLevel == SnmpSecurityLevel.AuthPriv && target.PrivacyPassword.Length < 8)
            throw new ArgumentException("SNMPv3 privacy passphrase must be at least 8 characters.", nameof(target));
    }

#pragma warning disable CS0618 // SHA-1 remains an explicit legacy interoperability choice for older SNMPv3 agents.
    private static IAuthenticationProvider CreateAuthentication(SnmpTarget target) => target.Authentication switch
    {
        SnmpAuthentication.Sha1 => new SHA1AuthenticationProvider(new OctetString(target.AuthenticationPassword)),
        _ => new SHA256AuthenticationProvider(new OctetString(target.AuthenticationPassword))
    };
#pragma warning restore CS0618
}
