using System.Security.Cryptography;
using System.Text;

namespace MonitorHub.WindowsProviders;

/// <summary>Protects per-user integration configuration with Windows DPAPI. The current Windows account must decrypt it.</summary>
public sealed class DpapiSecretProtector
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("MonitorHub integration profile v1");
    public byte[] Protect(string plaintext) => ProtectedData.Protect(Encoding.UTF8.GetBytes(plaintext), Entropy, DataProtectionScope.CurrentUser);
    public string Unprotect(byte[] protectedData) => Encoding.UTF8.GetString(ProtectedData.Unprotect(protectedData, Entropy, DataProtectionScope.CurrentUser));
}
