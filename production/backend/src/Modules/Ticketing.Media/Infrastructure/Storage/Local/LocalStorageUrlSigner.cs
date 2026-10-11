using Microsoft.AspNetCore.DataProtection;
using System.Security.Cryptography;

namespace Ticketing.Media.Infrastructure.Storage.Local;

public sealed class LocalStorageUrlSigner(IDataProtectionProvider protection)
{
    public string Sign(string key, string purpose, string method, TimeSpan expiry)
    {
        if (expiry <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(expiry));
        return Protector(purpose, method).Protect(key, expiry);
    }

    public bool Validate(string? token, string key, string purpose, string method)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 8192) return false;
        try
        {
            return string.Equals(Protector(purpose, method).Unprotect(token), key, StringComparison.Ordinal);
        }
        catch (CryptographicException) { return false; }
    }

    private ITimeLimitedDataProtector Protector(string purpose, string method)
        => protection.CreateProtector("Ticketing.Media.LocalStorage.v1", purpose, method)
            .ToTimeLimitedDataProtector();
}
