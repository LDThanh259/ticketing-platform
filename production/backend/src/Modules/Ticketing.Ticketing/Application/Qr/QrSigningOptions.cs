namespace Ticketing.Ticketing.Application.Qr;

/// <summary>
/// Cấu hình ký token vé (D5 chốt 2026-09-30 cho thuật toán/payload/TTL; <c>iss</c>/<c>aud</c>
/// và chu kỳ xoay vòng vẫn để Security chốt — giá trị dưới đây là <b>đề xuất của agent</b>).
///
/// <para>Bind từ <c>Ticketing:Qr</c>. Private key chỉ nên đến từ secret manager/environment;
/// KHÔNG ghi vào repo và KHÔNG log.</para>
/// </summary>
public sealed class QrSigningOptions
{
    public const string SectionName = "Ticketing:Qr";

    /// <summary>Claim <c>iss</c>. Đề xuất: URL API công khai của hệ thống.</summary>
    public string Issuer { get; set; } = "https://api.ticketing.local";

    /// <summary>Claim <c>aud</c>. Đề xuất: định danh verifier (Admission).</summary>
    public string Audience { get; set; } = "ticketing-admission";

    /// <summary>Cộng thêm vào giờ kết thúc show để tính <c>exp</c> (D5 mục 3: 24 giờ).</summary>
    public TimeSpan ExpiryBuffer { get; set; } = TimeSpan.FromHours(24);

    /// <summary>Sai số chấp nhận được khi kiểm tra hạn (giây).</summary>
    public int ClockSkewSeconds { get; set; } = 60;

    /// <summary>
    /// Danh sách key. Bắt buộc đúng MỘT key <see cref="QrKeyStatus.Active"/> tại một thời điểm;
    /// key <see cref="QrKeyStatus.Retired"/> vẫn được dùng để xác minh trong overlap window.
    /// </summary>
    public List<QrKeyOptions> Keys { get; set; } = [];
}

/// <summary>Một key trong key ring.</summary>
public sealed class QrKeyOptions
{
    /// <summary>Định danh key đưa vào header token và payload.</summary>
    public string Kid { get; set; } = string.Empty;

    /// <summary>Private key PKCS#8 ở dạng PEM (chuỗi nhiều dòng) hoặc base64 của PEM đó; chỉ dùng khi PrivateKeyFile trống.</summary>
    public string PrivateKeyPem { get; set; } = string.Empty;

    /// <summary>Mounted secret file containing PKCS#8 PEM; takes precedence over PrivateKeyPem and never falls back if unreadable.</summary>
    public string PrivateKeyFile { get; set; } = string.Empty;

    /// <summary>Thời điểm bắt đầu dùng để ký/xác minh.</summary>
    public DateTimeOffset NotBefore { get; set; } = DateTimeOffset.UnixEpoch;

    /// <summary>Hết hạn, hoặc <c>null</c>.</summary>
    public DateTimeOffset? NotAfter { get; set; }

    /// <summary>Trạng thái: Active (ký), Retired (chỉ xác minh), Revoked (từ chối mọi token).</summary>
    public QrKeyStatus Status { get; set; } = QrKeyStatus.Active;
}

/// <summary>Trạng thái key trong vòng đời.</summary>
public enum QrKeyStatus
{
    /// <summary>Key đang ký token mới.</summary>
    Active = 0,

    /// <summary>Đã xoay vòng: không ký nữa nhưng vẫn xác minh được trong overlap window.</summary>
    Retired = 1,

    /// <summary>Bị thu hồi khẩn cấp (private key bị lộ): mọi token ký bằng key này bị từ chối.</summary>
    Revoked = 2
}
