using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Ticketing.Core.Contracts;

namespace Ticketing.Ticketing.Application.Qr;

/// <summary>
/// Key ring ký token vé. Thuộc DUY NHẤT module Ticketing: private key không đi qua contract,
/// không sang Admission và không ra client.
///
/// <para>Cấu hình hợp lệ yêu cầu đúng MỘT key <see cref="QrKeyStatus.Active"/>. Thiếu hoặc
/// nhiều hơn một key Active ⇒ ring không dựng được và endpoint QR trả
/// <c>QR_NOT_CONFIGURED</c> (503) thay vì ký bằng key sai.</para>
/// </summary>
public sealed class QrKeyRing
{
    private readonly QrSigningOptions _options;
    private readonly Lazy<IReadOnlyList<LoadedKey>> _keys;

    public QrKeyRing(IOptions<QrSigningOptions> options)
    {
        _options = options.Value;
        _keys = new Lazy<IReadOnlyList<LoadedKey>>(Load, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>Lỗi cấu hình; <c>null</c> khi cấu hình dùng được.</summary>
    public string? ConfigurationError
    {
        get
        {
            try
            {
                _ = _keys.Value;
                return null;
            }
            catch (QrKeyConfigurationException ex)
            {
                return ex.Message;
            }
        }
    }

    public bool IsConfigured => ConfigurationError is null;

    /// <summary>Key đang dùng để ký token mới.</summary>
    public LoadedKey Active
    {
        get
        {
            EnsureConfigured();
            return _keys.Value.Single(k => k.Status == QrKeyStatus.Active);
        }
    }

    /// <summary>Public key cho verifier, theo contract D6 (chỉ public, không có private).</summary>
    public IReadOnlyList<TicketQrPublicKey> VerificationKeys()
    {
        EnsureConfigured();
        return _keys.Value
            .Select(k => new TicketQrPublicKey(
                k.Kid,
                TicketQrVerifier.Algorithm,
                Convert.ToBase64String(k.PublicKey.ExportSubjectPublicKeyInfo()),
                k.NotBefore,
                k.NotAfter,
                k.Status != QrKeyStatus.Revoked))
            .ToList();
    }

    private void EnsureConfigured()
    {
        var error = ConfigurationError;
        if (error is not null) throw new QrKeyConfigurationException(error);
    }

    private IReadOnlyList<LoadedKey> Load()
    {
        if (string.IsNullOrWhiteSpace(_options.Issuer))
            throw new QrKeyConfigurationException("Ticketing:Qr:Issuer is required.");
        if (string.IsNullOrWhiteSpace(_options.Audience))
            throw new QrKeyConfigurationException("Ticketing:Qr:Audience is required.");
        if (_options.Keys.Count == 0)
            throw new QrKeyConfigurationException(
                "No QR signing key configured. Provide Ticketing:Qr:Keys (secret manager).");

        var loaded = new List<LoadedKey>( _options.Keys.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in _options.Keys)
        {
            if (string.IsNullOrWhiteSpace(key.Kid))
                throw new QrKeyConfigurationException("Every QR signing key needs a Kid.");
            if (!seen.Add(key.Kid))
                throw new QrKeyConfigurationException($"Duplicate QR key kid '{key.Kid}'.");
            if (key.NotAfter is DateTimeOffset notAfter && notAfter <= key.NotBefore)
                throw new QrKeyConfigurationException($"QR key '{key.Kid}' has NotAfter <= NotBefore.");
            // D5 chốt 2026-10-02: key đã rút khỏi vòng ký PHẢI khai hạn dùng, và hạn đó là cam kết
            // "giữ key này tới khi token cuối cùng nó ký hết hạn cộng clock skew". Token sinh theo
            // yêu cầu (D7) nên không lưu DB để suy ra mốc cuối từ dữ liệu — nên mốc đó buộc
            // phải khai tay trong cấu hình. Bỏ trống thì không có gì ngăn vận hành xóa key sớm,
            // và mọi vé đã phát QR bằng key đó bị từ chối ở cổng.
            if (key.Status != QrKeyStatus.Active && key.NotAfter is null)
                throw new QrKeyConfigurationException(
                    $"QR key '{key.Kid}' is {key.Status} but has no NotAfter. Set NotAfter to the " +
                    "expiry of the last token it signed plus clock skew (token TTL = show end + 24h).");

            loaded.Add(new LoadedKey(
                key.Kid, key.Status, key.NotBefore, key.NotAfter, ImportPrivateKey(key)));
        }

        var active = loaded.Count(k => k.Status == QrKeyStatus.Active);
        if (active != 1)
            throw new QrKeyConfigurationException(
                $"Exactly one QR key must be Active; found {active}. " +
                "Set the new key Active and the previous one Retired during the rotation overlap.");

        return loaded;
    }

    private static ECDsa ImportPrivateKey(QrKeyOptions key)
    {
        // Chấp nhận PEM nhiều dòng hoặc base64 của PEM (secret manager hay trả base64).
        // Giải mã base64 nằm TRONG try: FromBase64String ném FormatException, mà ngoài try thì
        // lỗi đó thoát ra dưới dạng FormatException thay vì QrKeyConfigurationException —
        // khiến CheckInService (bắt TicketQrKeyUnavailableException) không bắt được và trả 500
        // thay vì 503, còn health check ném lỗi ra ngoài thay vì báo Unhealthy có lý do.
        var ecdsa = ECDsa.Create();
        try
        {
            var pem = !string.IsNullOrWhiteSpace(key.PrivateKeyFile)
                ? File.ReadAllText(key.PrivateKeyFile).Trim()
                : key.PrivateKeyPem.Trim();
            var text = pem.StartsWith("-----", StringComparison.Ordinal)
                ? pem
                : System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(pem));

            ecdsa.ImportFromPem(text);
            if (!string.Equals(
                    ecdsa.ExportParameters(false).Curve.Oid.Value,
                    "1.2.840.10045.3.1.7",
                    StringComparison.Ordinal))
                throw new CryptographicException("QR signing keys must use P-256.");
            return ecdsa;
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException or FormatException or IOException or UnauthorizedAccessException)
        {
            ecdsa.Dispose();
            throw new QrKeyConfigurationException(
                $"QR key '{key.Kid}' has an unreadable private key (expected ES256/P-256 PKCS#8 PEM, raw or base64).");
        }
    }
}

/// <summary>Một key đã nạp vào bộ nhớ.</summary>
public sealed class LoadedKey(
    string kid,
    QrKeyStatus status,
    DateTimeOffset notBefore,
    DateTimeOffset? notAfter,
    ECDsa privateKey)
{
    public string Kid { get; } = kid;
    public QrKeyStatus Status { get; } = status;
    public DateTimeOffset NotBefore { get; } = notBefore;
    public DateTimeOffset? NotAfter { get; } = notAfter;

    /// <summary>Private key — chỉ dùng để KÝ, không bao giờ export ra contract hay log.</summary>
    public ECDsa PrivateKey { get; } = privateKey;

    /// <summary>Public key tương ứng, dùng cho self-verify và cho contract D6.</summary>
    public ECDsa PublicKey
    {
        get
        {
            var publicKey = ECDsa.Create();
            publicKey.ImportSubjectPublicKeyInfo(PrivateKey.ExportSubjectPublicKeyInfo(), out _);
            return publicKey;
        }
    }
}

/// <summary>Cấu hình key không dùng được (thiếu key, nhiều key Active, PEM hỏng...).</summary>
public sealed class QrKeyConfigurationException(string message, Exception? inner = null)
    : TicketQrKeyUnavailableException(message, inner);
