namespace Ticketing.Core.Contracts;

/// <summary>
/// Payload của token vé, đúng theo D5 (chốt 2026-09-30): chỉ gồm
/// <c>ticketId, showId, tokenVersion, kid, iss, aud, iat, exp</c>.
///
/// <para><b>KHÔNG</b> có: tên/email/điện thoại (PII), order, payment, mã ghế hay section.
/// Ghế KHÔNG nằm trong QR (D9 mục 3) — staff đọc ghế từ contract check-in khi quét, không
/// đọc từ token, nên vé in/photo vẫn không lộ ghế.</para>
///
/// <param name="TicketId">Id vé (UUID) — trùng với <c>tickets.id</c>.</param>
/// <param name="ShowId">Show của vé; verifier bắt buộc so với show đang quét.</param>
/// <param name="TokenVersion">
/// Version token lúc phát hành. Mỗi lần vé bị thu hồi version tăng (TICKETING-003) nên QR đã
/// chụp trước đó tự nhiên không còn khớp — không cần thu hồi danh sách token.
/// </param>
/// <param name="Kid">Key đã ký token.</param>
/// <param name="Iss">Issuer — <b>đề xuất của agent</b>, D5 để Security chốt.</param>
/// <param name="Aud">Audience — <b>đề xuất của agent</b>, D5 để Security chốt.</param>
/// <param name="Iat">Thời điểm phát token (Unix seconds).</param>
/// <param name="Exp">Hết hạn = hết show + 24h (D5 mục 3).</param>
public sealed record TicketQrPayload(
    string TicketId,
    string ShowId,
    int TokenVersion,
    string Kid,
    string Iss,
    string Aud,
    long Iat,
    long Exp);

/// <summary>Kết quả xác minh token vé, dùng chung cho verifier của Admission.</summary>
public enum TicketQrVerificationOutcome
{
    /// <summary>Chữ ký hợp lệ, đúng issuer/audience, còn hạn.</summary>
    Valid = 0,

    /// <summary>Cấu trúc token sai (không phải compact JWS, thiếu claim).</summary>
    Malformed = 1,

    /// <summary>Header không nói <c>kid</c> nào và danh sách key không khớp token nào.</summary>
    UnknownKey = 2,

    /// <summary>Key đã bị thu hồi khẩn cấp (<c>AcceptsVerification = false</c>).</summary>
    RevokedKey = 3,

    /// <summary>Chữ ký sai, hoặc thuật toán không phải ES256.</summary>
    BadSignature = 4,

    /// <summary>Token đã hết hạn theo <c>exp</c>.</summary>
    Expired = 5,

    /// <summary>Chưa tới <c>nbf</c>/quá sớm — token không có hiệu lực.</summary>
    NotYetValid = 6,

    /// <summary><c>iss</c> hoặc <c>aud</c> không khớp cấu hình.</summary>
    WrongIssuerOrAudience = 7
}

/// <summary>
/// Kết quả xác minh chi tiết. <b>Không</b> chứa chữ ký, token đầy đủ hay PII — chỉ đủ để map
/// sang mã lỗi trả cho staff.
/// </summary>
/// <param name="Outcome">Kết quả.</param>
/// <param name="Payload">Payload đã giải mã khi token hợp lệ; <c>null</c> khi không hợp lệ.</param>
/// <param name="Kid">Key đã dùng để xác minh; <c>null</c> khi không xác định được.</param>
public sealed record TicketQrVerification(
    TicketQrVerificationOutcome Outcome,
    TicketQrPayload? Payload,
    string? Kid);