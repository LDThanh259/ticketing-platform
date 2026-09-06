namespace Ticketing.Identity;

public sealed class AuthServerOptions
{
    public string Issuer { get; set; } = "http://localhost:5000/";
    public string BffClientId { get; set; } = "ticketing-bff";
    public string? BffClientSecret { get; set; }
    public string? SigningCertificatePath { get; set; }
    public string? SigningCertificatePassword { get; set; }
    public string? DataProtectionKeyPath { get; set; }
    public string? MachineClientSecret { get; set; }
    public string BearerMode { get; set; } = "Dual";
}
