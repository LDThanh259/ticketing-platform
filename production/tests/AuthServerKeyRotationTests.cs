using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Server;
using Xunit;

namespace Ticketing.Api.Tests;

/// <summary>
/// IDENTITY-MIG-013 — key rotation overlap: khi cấu hình certificate cũ + mới,
/// OpenIddict phải đăng ký CẢ HAI signing/encryption credentials (JWKS sẽ chứa cả
/// hai kid; token mới ký bằng credential mới). Không cần DB — chỉ assert options.
/// </summary>
public sealed class AuthServerKeyRotationTests : IDisposable
{
    private readonly string _oldPath;
    private readonly string _newPath;

    public AuthServerKeyRotationTests()
    {
        _oldPath = CreatePfx("ticketing-old");
        _newPath = CreatePfx("ticketing-new");
    }

    public void Dispose()
    {
        File.Delete(_oldPath);
        File.Delete(_newPath);
    }

    [Fact]
    public void PreviousAndCurrentCertificates_AreBothRegistered_AsSigningAndEncryption()
    {
        var services = new ServiceCollection();
        services.AddOpenIddict().AddServer(options =>
        {
            options
                .SetIssuer(new Uri("https://auth.ticketing.example/"))
                .SetAuthorizationEndpointUris("/connect/authorize")
                .SetTokenEndpointUris("/connect/token")
                .AllowAuthorizationCodeFlow()
                .RequireProofKeyForCodeExchange();

            // rotation overlap: old trước, new sau (giống IdentityModuleExtensions)
            options.AddEncryptionCertificate(Load(_oldPath, null))
                .AddSigningCertificate(Load(_oldPath, null));
            options.AddEncryptionCertificate(Load(_newPath, null))
                .AddSigningCertificate(Load(_newPath, null));
        });

        using var provider = services.BuildServiceProvider();
        var serverOptions = provider.GetRequiredService<IOptions<OpenIddictServerOptions>>().Value;

        Assert.Equal(2, serverOptions.SigningCredentials.Count);
        Assert.Equal(2, serverOptions.EncryptionCredentials.Count);

        // kid được OpenIddict gán khi sinh JWKS; tại đây chứng minh hai certificate
        // riêng biệt (thumbprint khác nhau) đã được đăng ký cho cả signing lẫn encryption.
        var signThumbprints = serverOptions.SigningCredentials
            .Select(c => ((X509SecurityKey)c.Key).Certificate.Thumbprint)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(2, signThumbprints.Length);

        var encThumbprints = serverOptions.EncryptionCredentials
            .Select(c => ((X509SecurityKey)c.Key).Certificate.Thumbprint)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(2, encThumbprints.Length);
    }

    private static string CreatePfx(string subjectName)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest($"CN={subjectName}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        var path = Path.Combine(Path.GetTempPath(), $"{subjectName}-{Guid.NewGuid():N}.pfx");
        File.WriteAllBytes(path, certificate.Export(X509ContentType.Pkcs12));
        return path;
    }

    private static X509Certificate2 Load(string path, string? password) =>
        X509CertificateLoader.LoadPkcs12FromFile(
            path,
            password,
            X509KeyStorageFlags.MachineKeySet | X509KeyStorageFlags.EphemeralKeySet);
}
