using Microsoft.Data.Sqlite;

namespace MonitorHub.Core.Persistence;

public sealed record ProtectedSnmpProfile(string Id, string Host, int Port, string Protocol, byte[] ProtectedProfile, DateTimeOffset AddedUtc);

public sealed class SnmpProfileStore(string connectionString)
{
    public async Task SaveAsync(ProtectedSnmpProfile profile, CancellationToken cancellationToken = default)
    {
        if (!System.Net.IPAddress.TryParse(profile.Host, out _)) throw new ArgumentException("SNMP profiles require a literal IP address.", nameof(profile));
        if (profile.Port is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(profile.Port));
        if (profile.ProtectedProfile.Length == 0) throw new ArgumentException("Protected profile data is required.", nameof(profile));
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO SnmpDevices(Id,Host,Port,Protocol,ProtectedProfile,AddedUtc) VALUES($id,$host,$port,$protocol,$protected,$added) ON CONFLICT(Id) DO UPDATE SET Host=excluded.Host,Port=excluded.Port,Protocol=excluded.Protocol,ProtectedProfile=excluded.ProtectedProfile";
        command.Parameters.AddWithValue("$id", profile.Id); command.Parameters.AddWithValue("$host", profile.Host);
        command.Parameters.AddWithValue("$port", profile.Port); command.Parameters.AddWithValue("$protocol", profile.Protocol);
        command.Parameters.Add("$protected", SqliteType.Blob).Value = profile.ProtectedProfile;
        command.Parameters.AddWithValue("$added", profile.AddedUtc.UtcDateTime.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ProtectedSnmpProfile>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        var command = connection.CreateCommand(); command.CommandText = "SELECT Id,Host,Port,Protocol,ProtectedProfile,AddedUtc FROM SnmpDevices ORDER BY AddedUtc";
        var profiles = new List<ProtectedSnmpProfile>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) profiles.Add(new ProtectedSnmpProfile(reader.GetString(0), reader.GetString(1), reader.GetInt32(2), reader.GetString(3), (byte[])reader[4], DateTimeOffset.Parse(reader.GetString(5))));
        return profiles;
    }

    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqliteConnection(connectionString); await connection.OpenAsync(cancellationToken);
        var command = connection.CreateCommand(); command.CommandText = "DELETE FROM SnmpDevices WHERE Id=$id"; command.Parameters.AddWithValue("$id", id);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
