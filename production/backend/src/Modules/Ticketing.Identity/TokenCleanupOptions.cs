namespace Ticketing.Identity;

/// <summary>
/// Cấu hình cleanup token/authorization OpenIddict hết hạn (IDENTITY-MIG-013),
/// section "Identity:TokenCleanup". Worker chạy ở nhánh Postgres.
/// </summary>
public sealed class TokenCleanupOptions
{
    public bool Enabled { get; init; } = true;

    public int IntervalMinutes { get; init; } = 60;

    public int BatchSize { get; init; } = 500;

    public bool IsEnabled => Enabled;
}
