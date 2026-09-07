namespace Ticketing.Identity;

/// <summary>
/// Cấu hình import Keycloak user (IDENTITY-MIG-012), section "Identity:KeycloakImport".
/// Mặc định tắt: worker chỉ đăng ký khi FilePath được set. Mode mặc định DryRun.
/// </summary>
public sealed class KeycloakImportOptions
{
    public string? FilePath { get; init; }

    public string Mode { get; init; } = "DryRun";

    public int BatchSize { get; init; } = 100;

    public bool IsEnabled => !string.IsNullOrWhiteSpace(FilePath);
}
