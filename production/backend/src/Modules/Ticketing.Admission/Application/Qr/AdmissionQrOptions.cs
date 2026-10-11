namespace Ticketing.Admission.Application.Qr;

/// <summary>
/// Cấu hình VERIFY token vé ở phía Admission (D6 — đề xuất của agent, owner chưa chốt).
///
/// <para><b>Chỉ chứa issuer/audience/sai số thời gian — KHÔNG chứa khóa.</b> Khóa công khai
/// đến từ <c>ITicketQrKeyProvider</c> (contract D6) do Ticketing cấp; Admission không bao giờ
/// có private key và không tự sao chép key vào cấu hình riêng. Lý do: cấu hình key lặp lại ở
/// hai nơi là cách chắc chắn nhất để verifier và signer lệch nhau — lúc đó vé hợp lệ bị từ chối
/// ở cổng, và triệu chứng là "một số vé không quét được" chứ không phải lỗi cấu hình.</para>
///
/// <para>Bind từ <c>Admission:Qr</c>. Ở non-prod dùng giá trị riêng (D5 đang chờ Security chốt
/// literal <c>iss</c>/<c>aud</c>).</para>
/// </summary>
public sealed class AdmissionQrOptions
{
    public const string SectionName = "Admission:Qr";

    /// <summary>Claim <c>iss</c> bắt buộc trong token vé.</summary>
    public string Issuer { get; set; } = string.Empty;

    /// <summary>Claim <c>aud</c> bắt buộc trong token vé.</summary>
    public string Audience { get; set; } = string.Empty;

    /// <summary>Sai số thời gian chấp nhận được (giây) cho <c>exp</c>/<c>nbf</c>.</summary>
    public int ClockSkewSeconds { get; set; } = 60;

    /// <summary>Thiếu issuer/audience ⇒ cấu hình dùng không được (verifier sẽ từ chối mọi vé).</summary>
    public string? ConfigurationError =>
        string.IsNullOrWhiteSpace(Issuer) || string.IsNullOrWhiteSpace(Audience)
            ? "Admission:Qr requires Issuer and Audience."
            : null;
}
