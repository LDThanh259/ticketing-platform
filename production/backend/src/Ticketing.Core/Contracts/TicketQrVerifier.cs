using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ticketing.Core.Contracts;

/// <summary>
/// Xác minh token vé (compact JWS, ES256) dùng chung: Ticketing dùng cho test và self-check,
/// Admission dùng ở đường quét vé.
///
/// <para>Vai trò của verifier CHỈ là kiểm tra toán học + claim. Việc "vé này còn hiệu lực
/// không" phải tra qua contract trạng thái vé của Ticketing: chữ ký đúng không có nghĩa vé
/// chưa bị thu hồi (TICKETING-003 tăng <c>tokenVersion</c> khi thu hồi).</para>
///
/// <para><b>Không log</b> token, chữ ký hay payload ở đây. Lỗi trả về là mã enum, không kèm
/// nội dung token — tránh rò bí mật qua log lỗi.</para>
/// </summary>
public static class TicketQrVerifier
{
    /// <summary>Thuật toán D5 chốt. Không chấp nhận <c>none</c> hay thuật toán đối xứng.</summary>
    public const string Algorithm = "ES256";

    /// <summary>Claim trong token dùng camelCase đúng tên trong D5; record viết PascalCase.</summary>
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    /// <summary>
    /// Xác minh <paramref name="token"/> bằng danh sách public key cho phép.
    /// </summary>
    /// <param name="token">Compact JWS. <b>Không</b> được log hay lưu.</param>
    /// <param name="keys">Key theo <c>kid</c>, có thể gồm cả key đã thu hồi để trả mã lỗi đúng.</param>
    /// <param name="expectedIssuer">Issuer bắt buộc (<c>iss</c>).</param>
    /// <param name="expectedAudience">Audience bắt buộc (<c>aud</c>).</param>
    /// <param name="now">Mốc thời gian kiểm tra, mặc định <see cref="DateTimeOffset.UtcNow"/>.</param>
    /// <param name="clockSkew">
    /// Sai số chấp nhận được (giây) cho <c>exp</c>/<c>iat</c>. Scanner đồng bộ sai vài giây là
    /// bình thường; mặc định 60s. <b>Không</b> dùng sai số lớn để kéo dài hạn token.
    /// </param>
    public static TicketQrVerification Verify(
        string? token,
        IReadOnlyList<TicketQrPublicKey> keys,
        string expectedIssuer,
        string expectedAudience,
        DateTimeOffset? now = null,
        TimeSpan? clockSkew = null)
    {
        if (string.IsNullOrWhiteSpace(token)) return Malformed();

        var parts = token.Split('.');
        if (parts.Length != 3) return Malformed();

        TicketQrHeader? header;
        TicketQrPayload? payload;
        byte[] signature;
        try
        {
            header = JsonSerializer.Deserialize<TicketQrHeader>(Decode(parts[0]), JsonOptions);
            payload = JsonSerializer.Deserialize<TicketQrPayload>(Decode(parts[1]), JsonOptions);
            signature = Decode(parts[2]);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or ArgumentException
                                      or DecoderFallbackException or OverflowException)
        {
            return Malformed();
        }

        if (header is null || payload is null) return Malformed();
        if (!string.Equals(header.Alg, Algorithm, StringComparison.Ordinal))
            return new TicketQrVerification(TicketQrVerificationOutcome.BadSignature, null, header.Kid);

        if (string.IsNullOrWhiteSpace(payload.TicketId) || string.IsNullOrWhiteSpace(payload.ShowId))
            return Malformed();

        if (string.IsNullOrWhiteSpace(header.Kid) || !string.Equals(header.Kid, payload.Kid, StringComparison.Ordinal))
            return new TicketQrVerification(TicketQrVerificationOutcome.Malformed, null, header.Kid);

        var key = keys.FirstOrDefault(k => string.Equals(k.Kid, header.Kid, StringComparison.Ordinal));
        if (key is null)
            return new TicketQrVerification(TicketQrVerificationOutcome.UnknownKey, null, header.Kid);
        if (!key.AcceptsVerification)
            return new TicketQrVerification(TicketQrVerificationOutcome.RevokedKey, null, header.Kid);

        var skew = clockSkew ?? TimeSpan.FromSeconds(60);
        var current = now ?? DateTimeOffset.UtcNow;

        if (key.NotBefore > current + skew)
            return new TicketQrVerification(TicketQrVerificationOutcome.NotYetValid, null, key.Kid);
        if (key.NotAfter is DateTimeOffset notAfter && notAfter < current - skew)
            return new TicketQrVerification(TicketQrVerificationOutcome.Expired, null, key.Kid);

        if (!VerifySignature(parts, signature, key))
            return new TicketQrVerification(TicketQrVerificationOutcome.BadSignature, null, key.Kid);

        if (payload.Exp <= current.ToUnixTimeSeconds() - skew.TotalSeconds)
            return new TicketQrVerification(TicketQrVerificationOutcome.Expired, key.Kid == payload.Kid ? payload : null, key.Kid);

        if (!string.Equals(payload.Iss, expectedIssuer, StringComparison.Ordinal)
            || !string.Equals(payload.Aud, expectedAudience, StringComparison.Ordinal))
            return new TicketQrVerification(TicketQrVerificationOutcome.WrongIssuerOrAudience, null, key.Kid);

        return new TicketQrVerification(TicketQrVerificationOutcome.Valid, payload, key.Kid);
    }

    private static bool VerifySignature(string[] parts, byte[] signature, TicketQrPublicKey key)
    {
        if (!string.Equals(key.Algorithm, Algorithm, StringComparison.Ordinal)) return false;
        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key.PublicKeySpkiBase64), out _);
            // Compact JWS dùng chữ ký R||S (64 byte cho P-256), khác với định dạng DER mặc định.
            return ecdsa.VerifyData(
                Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"), signature, HashAlgorithmName.SHA256);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException)
        {
            // Key hỏng cấu hình ⇒ coi như không xác minh được, KHÔNG ném lỗi ra ngoài.
            return false;
        }
    }

    private static byte[] Decode(string segment)
    {
        var padded = segment.Replace('-', '+').Replace('_', '/');
        padded = (padded.Length % 4) switch
        {
            2 => padded + "==",
            3 => padded + "=",
            0 => padded,
            _ => throw new FormatException("Invalid base64url segment.")
        };
        return Convert.FromBase64String(padded);
    }

    private static TicketQrVerification Malformed() =>
        new(TicketQrVerificationOutcome.Malformed, null, null);

    private sealed record TicketQrHeader(
        [property: JsonPropertyName("alg")] string Alg,
        [property: JsonPropertyName("typ")] string? Typ,
        [property: JsonPropertyName("kid")] string? Kid);
}