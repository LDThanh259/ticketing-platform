using Microsoft.AspNetCore.Identity;
using Ticketing.Identity.Application.Import;
using Ticketing.Identity.Infrastructure.Persistence.Auth;

namespace Ticketing.Identity.Infrastructure.Import;

/// <summary>
/// Sinh password-reset token bằng ASP.NET Core Identity (Data Protection) cho
/// user vừa import. User chưa cần tồn tại trong DB khi gọi — provider chỉ cần
/// id + security stamp, stamp được lưu vào auth.users trong cùng batch.
/// </summary>
public sealed class UserManagerKeycloakResetTokenGenerator(UserManager<ApplicationUser> users)
    : IKeycloakUserResetTokenGenerator
{
    public Task<string> GenerateAsync(
        Guid userId,
        string normalizedEmail,
        string securityStamp,
        CancellationToken cancellationToken = default)
    {
        var user = new ApplicationUser
        {
            Id = userId,
            UserName = normalizedEmail,
            NormalizedUserName = normalizedEmail.ToUpperInvariant(),
            Email = normalizedEmail,
            NormalizedEmail = normalizedEmail.ToUpperInvariant(),
            SecurityStamp = securityStamp
        };
        return users.GeneratePasswordResetTokenAsync(user);
    }
}
