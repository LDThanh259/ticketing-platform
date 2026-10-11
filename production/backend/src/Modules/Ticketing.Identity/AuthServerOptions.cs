namespace Ticketing.Identity;

public sealed class AuthServerOptions
{
    public string Issuer { get; set; } = "http://localhost:5000/";
    public string? InternalIssuer { get; set; }
    public string BffClientId { get; set; } = "ticketing-bff";
    public string? BffClientSecret { get; set; }
    public string[] AllowedRedirectUris { get; set; } = [];
    public string[] AllowedPostLogoutRedirectUris { get; set; } = [];

    public void ValidateRedirectUris(bool isDevelopment)
    {
        if (AllowedRedirectUris.Length == 0)
        {
            throw new InvalidOperationException("AuthServer:AllowedRedirectUris must contain an exact callback URI.");
        }

        foreach (var value in AllowedRedirectUris.Concat(AllowedPostLogoutRedirectUris))
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttps && !(isDevelopment && uri.Scheme == Uri.UriSchemeHttp))
                || string.IsNullOrEmpty(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo)
                || !string.IsNullOrEmpty(uri.Fragment) || value.Contains('*'))
            {
                throw new InvalidOperationException("AuthServer redirect URIs must be exact absolute HTTPS URLs (HTTP is allowed only in Development), without credentials, fragments or wildcards.");
            }
        }
    }
    public string? SigningCertificatePath { get; set; }
    public string? SigningCertificatePassword { get; set; }

    /// <summary>Certificate cũ trong rotation window (optional). Khi đặt, token cũ
    /// vẫn được chấp nhận tới hết TTL và cả hai key xuất hiện trên JWKS; token mới
    /// ký bằng certificate mới (SigningCertificatePath).</summary>
    public string? PreviousSigningCertificatePath { get; set; }
    public string? PreviousSigningCertificatePassword { get; set; }

    public string? DataProtectionKeyPath { get; set; }
    public string? MachineClientSecret { get; set; }
    public string BearerMode { get; set; } = "Dual";
}
