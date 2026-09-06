namespace Ticketing.Identity;

/// <summary>
/// Cấu hình policy "PrivilegedMfa" (IDENTITY-042), section "Identity:Mfa".
///
/// Định nghĩa "phiên xác thực MẠNH/verified" theo claim có trong TOKEN DO SERVER
/// VALIDATE (id_token/access_token nhận từ token endpoint Keycloak qua BFF, hoặc
/// bearer JWT được JwtBearer kiểm chứng chữ ký/issuer/audience). Giá trị acr/amr
/// phụ thuộc realm Keycloak nên KHÔNG hardcode trong code — realm phải được cấu
/// hình kèm (conditional OTP/step-up + mapper acr) và các giá trị được liệt kê
/// tại đây theo môi trường. Không bao giờ đọc acr/amr từ request/body client.
/// </summary>
public sealed class MfaOptions
{
    /// <summary>
    /// Bật/tắt thực thi policy. true (mặc định) = endpoint đặc quyền bị chặn khi
    /// phiên chưa có bằng chứng MFA. false = policy pass (fail-open) dùng cho môi
    /// trường chưa bật MFA ở IdP hoặc rollback khẩn cấp; phải log cảnh báo lúc boot.
    /// </summary>
    public bool Enabled { get; init; } = true;

    /// <summary>
    /// Giá trị claim `acr` (Authentication Context Class Reference) được coi là
    /// xác thực mạnh/verified. Mặc định "phr" (phishing-resistant — chuẩn Keycloak
    /// khi conditional flow dùng WebAuthn/step-up). Nếu realm dùng giá trị khác
    /// (vd "phrh", "aal2", "2") phải liệt kê ở đây.
    /// </summary>
    public string[] VerifiedAcrValues { get; init; } = ["phr"];

    /// <summary>
    /// Giá trị claim `amr` (Authentication Methods References) chứng minh đã qua
    /// yếu tố thứ hai — bất kỳ giá trị nào trong danh sách này đều tính là MFA
    /// (any-of). Mặc định theo method Keycloak: mfa/otp (TOTP), webauthn.
    /// `pwd` KHÔNG nằm trong danh sách — password đơn lẻ không phải MFA.
    /// </summary>
    public string[] MfaAmrValues { get; init; } = ["mfa", "otp", "webauthn"];

    /// <summary>
    /// Tập vai trò đặc quyền (so với SeedCatalog) phải xác thực MẠNH trước thao tác
    /// đặc quyền. Mặc định: admin + support (vai trò global seed với identity
    /// permission) và org_owner (MVP: Organizer Owner MFA bắt buộc). Dùng để log
    /// audit khi truy cập/deny endpoint đặc quyền — endpoint nào áp policy
    /// "PrivilegedMfa" là do khai báo [Authorize] tại controller/action.
    /// </summary>
    public string[] PrivilegedRoles { get; init; } = ["admin", "support", "org_owner"];
}
