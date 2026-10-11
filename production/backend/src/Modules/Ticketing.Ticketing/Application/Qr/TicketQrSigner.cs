using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Ticketing.Core.Contracts;

namespace Ticketing.Ticketing.Application.Qr;

/// <summary>Ký token vé. Chỉ sống trong module Ticketing.</summary>
public interface ITicketQrSigner
{
    /// <summary>
    /// Ký token cho một vé. Token là compact JWS ES256; <b>không</b> lưu vào DB, cache hay log.
    /// </summary>
    SignedTicketQr Sign(Guid ticketId, Guid showId, int tokenVersion, DateTimeOffset expiresAt);
}

/// <summary>Token đã ký + metadata an toàn để trả về client (không kèm chữ ký riêng).</summary>
/// <param name="Token">Compact JWS.</param>
/// <param name="Kid">Key đã ký.</param>
/// <param name="ExpiresAt">Thời điểm hết hạn.</param>
public sealed record SignedTicketQr(string Token, string Kid, DateTimeOffset ExpiresAt);

/// <summary>
/// Bộ ký ES256 theo D5 (chốt 2026-09-30).
///
/// <para><b>Không lưu token.</b> Token sinh theo yêu cầu mỗi lần gọi endpoint; không có bảng
/// hay cache token. Điều này giữ được vì payload chỉ gồm id + tokenVersion, còn tính hợp lệ
/// thật sự nằm ở trạng thái vé trong DB (mỗi lần thu hồi tăng tokenVersion).</para>
///
/// <para><b>Không log token/chữ ký</b> ở bất kỳ đâu trong class này.</para>
/// </summary>
public sealed class TicketQrSigner(
    QrKeyRing keyRing,
    IOptions<QrSigningOptions> options) : ITicketQrSigner
{
    private readonly QrSigningOptions _options = options.Value;

    public SignedTicketQr Sign(Guid ticketId, Guid showId, int tokenVersion, DateTimeOffset expiresAt)
    {
        var key = keyRing.Active;
        var issuedAt = DateTimeOffset.UtcNow;
        var payload = new TicketQrPayload(
            ticketId.ToString("D"),
            showId.ToString("D"),
            tokenVersion,
            key.Kid,
            _options.Issuer,
            _options.Audience,
            issuedAt.ToUnixTimeSeconds(),
            expiresAt.ToUnixTimeSeconds());

        var header = new QrHeader(TicketQrVerifier.Algorithm, "JWT", key.Kid);
        var headerSegment = Encode(JsonSerializer.SerializeToUtf8Bytes(header, TicketQrVerifier.JsonOptions));
        var payloadSegment = Encode(JsonSerializer.SerializeToUtf8Bytes(payload, TicketQrVerifier.JsonOptions));
        var signingInput = $"{headerSegment}.{payloadSegment}";

        // Compact JWS dùng chữ ký R||S (64 byte), KHÔNG phải DER.
        var signature = key.PrivateKey.SignData(
            Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

        return new SignedTicketQr($"{signingInput}.{Encode(signature)}", key.Kid, expiresAt);
    }

    private static string Encode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed record QrHeader(string Alg, string Typ, string Kid);
}