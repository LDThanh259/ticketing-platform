using System.Security.Cryptography;
using System.Text;

namespace Ticketing.Identity.Infrastructure;

/// <summary>
/// Shared SHA-256 helper for opaque session cookie secrets. The database stores
/// only the hash (sessions.id_hash); cookie creation and lookup must both use
/// this single implementation so the two sides can never drift.
/// </summary>
public static class SessionTokenHasher
{
    public static string Hash(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}

/// <summary>
/// Generates the high-entropy opaque secret stored in the ticketing_session cookie.
/// Deliberately not a sequential GUID: the value reveals nothing about the session
/// row and cannot be enumerated.
/// </summary>
public static class SessionTokenGenerator
{
    public static string NewSecret()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
