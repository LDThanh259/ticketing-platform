namespace Ticketing.Identity;

public sealed class AuthServerOptions
{
    public string Issuer { get; set; } = "http://localhost:5000/";
    public string? InternalIssuer { get; set; }
    public string BffClientId { get; set; } = "ticketing-bff";
    public string? BffClientSecret { get; set; }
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
