using Microsoft.AspNetCore.Identity;

namespace Ticketing.Identity.Infrastructure.Persistence.Auth;

public sealed class ApplicationUser : IdentityUser<Guid>
{
    public string? LegacyKeycloakSubject { get; set; }
    public bool PasswordResetRequired { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
