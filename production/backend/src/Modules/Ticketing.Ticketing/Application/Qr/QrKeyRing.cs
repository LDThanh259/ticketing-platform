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
        var pem = key.PrivateKeyPem.Trim();
        var text = pem.StartsWith("-----", StringComparison.Ordinal)
            ? pem
            : System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(pem));

        var ecdsa = ECDsa.Create();
        try
        {
            ecdsa.ImportFromPem(text);
            return ecdsa;
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException)
        {
            ecdsa.Dispose();
            throw new QrKeyConfigurationException(
                $"QR key '{key.Kid}' has an unreadable private key (expected ES256/P-256 PKCS#8 PEM).");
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
public sealed class QrKeyConfigurationException(string message) : Exception(message);