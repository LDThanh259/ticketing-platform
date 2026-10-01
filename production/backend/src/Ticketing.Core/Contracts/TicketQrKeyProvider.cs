namespace Ticketing.Core.Contracts;

/// <summary>
/// Một public key dùng để XÁC MINH token vé (D5/D6 chốt 2026-09-30 cho phần thuật toán).
///
/// <para>Contract này là kênh phân phối public key mà agent ĐỀ XUẤT cho D6 (còn mở):
/// Admission không đọc cấu hình của Ticketing và không bao giờ có private key.</para>
///
/// <para><b>Riêng tư:</b> object này chỉ chứa public key. Private key chỉ nằm trong key ring
/// của Ticketing và không bao giờ đi qua contract này.</para>
/// </summary>
/// <param name="Kid">Định danh khóa, nằm trong header token và trong payload.</param>
/// <param name="Algorithm">Luôn <c>ES256</c> theo D5.</param>
/// <param name="PublicKeySpkiBase64">Public key ở dạng SPKI base64 (chuẩn để import).</param>
/// <param name="NotBefore">Thời điểm key bắt đầu được dùng để xác minh.</param>
/// <param name="NotAfter">Hết hạn, hoặc <c>null</c> nếu không xác định.</param>
/// <param name="AcceptsVerification">
/// <c>false</c> khi key đã bị thu hồi khẩn cấp: verifier PHẢI từ chối mọi token ký bằng key này,
/// kể cả token còn trong overlap window. Đây là đường thu hồi khẩn cấp duy nhất khi private
/// key bị lộ.
/// </param>
public sealed record TicketQrPublicKey(
    string Kid,
    string Algorithm,
    string PublicKeySpkiBase64,
    DateTimeOffset NotBefore,
    DateTimeOffset? NotAfter,
    bool AcceptsVerification);

/// <summary>
/// Ticketing → Admission: danh sách public key được phép xác minh token vé.
///
/// <para>Triển khai nằm ở module Ticketing (key ring từ cấu hình/secret). Admission chỉ
/// ĐỌC contract này. Danh sách phải chứa cả key hiện tại và key trước đó để hỗ trợ overlap
/// khi xoay vòng (D5 mục 4).</para>
/// </summary>
public interface ITicketQrKeyProvider
{
    Task<IReadOnlyList<TicketQrPublicKey>> GetVerificationKeysAsync(
        CancellationToken cancellationToken = default);
}