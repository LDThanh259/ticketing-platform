using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Ticketing.Api;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Core.Contracts;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Inventory.Infrastructure.Persistence;
using Ticketing.Payment.Application;
using Ticketing.Payment.Contracts;
using Ticketing.Payment.Domain;
using Ticketing.Payment.Infrastructure;
using Ticketing.Payment.Persistence;
using Ticketing.Ticketing.Application.Qr;
using Microsoft.Extensions.Options;
using Xunit;

namespace Ticketing.Api.Tests;

/// <summary>
/// TICKETING blocker A — buyer phải TIẾP TỤC ĐƯỢC PayPal approval sau khi request bị retry
/// hoặc quay lại checkout.
///
/// Trước đây `POST /api/payments/paypal/attempts` trả replay KHÔNG có `redirectUrl` và trả
/// 409 `payment_attempt_active` khi gửi key mới trong lúc còn attempt Pending — buyer mắc kẹt
/// ở checkout, không thể phê duyệt nữa.
///
/// Đây là test BEHAVIOR ở ranh giới HTTP với provider double và InMemory DbContext: chứng minh
/// contract (URL trả lại, không tạo attempt mới, owner scoping, không bịa URL). Invariant
/// cột `ProviderApprovalUrl` + migration thuộc
/// <see cref="PaymentSettlementPostgresTests"/> và migration thật.
/// </summary>
public sealed class PayPalApprovalUrlTests : IDisposable
{
    private const string Path = "/api/payments/paypal/attempts";
    private const string Currency = "VND";
    private const long AmountMinor = 12500;

    private static readonly Guid BuyerId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid OtherBuyerId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private readonly ScriptedPaymentProvider _provider = new();
    private readonly WebApplicationFactory<Program> _factory;

    public PayPalApprovalUrlTests()
    {
        var database = $"paypal-approval-{Guid.NewGuid():N}";
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Postgres", "");
            builder.UseSetting("Payment:Reconciliation:Enabled", "false");
            builder.UseSetting("Payment:Vnpay:Enabled", "true");
            builder.ConfigureServices(services =>
            {
                ReplaceContext<PaymentDbContext>(services, database);
                ReplaceContext<BookingDbContext>(services, database);
                ReplaceContext<InventoryDbContext>(services, database);
                services.RemoveAll<global::Ticketing.Infrastructure.Persistence.ICrossModuleUnitOfWork>();
                services.AddSingleton<global::Ticketing.Infrastructure.Persistence.ICrossModuleUnitOfWork>(_ =>
                    new global::Ticketing.Infrastructure.Persistence.CrossModuleUnitOfWork(
                        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["ConnectionStrings:Postgres"] = "Host=localhost;Database=unused;Username=unused;Password=unused"
                        }).Build()));
                services.RemoveAll<IPaymentProvider>();
                services.AddSingleton<IPaymentProvider>(_provider);
                services.RemoveAll<IPaymentSettlementService>();
                services.AddSingleton<IPaymentSettlementService>(new FakeSettlementService());
            });
        });
    }

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task VnpayRoutes_AreNotMappedWhenDisabled()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Postgres", "");
            builder.UseSetting("Payment:Reconciliation:Enabled", "false");
            builder.UseSetting("Payment:Vnpay:Enabled", "false");
        });
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("Cookie", "XSRF-TOKEN=test");
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-XSRF-TOKEN", "test");

        using var attempt = await client.PostAsync("/api/payments/attempts",
            new StringContent("{}", Encoding.UTF8, "application/json"));
        using var ipn = await client.GetAsync("/api/payments/webhooks/vnpay/ipn");

        Assert.Equal(HttpStatusCode.NotFound, attempt.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, ipn.StatusCode);
    }

    [Fact]
    public async Task VnpayIpn_InvalidSignatureIsRejected()
    {
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync(
            "/api/payments/webhooks/vnpay/ipn?vnp_SecureHash=invalid");
        var body = await ReadJsonAsync(response);

        Assert.Equal("97", body.GetProperty("rspCode").GetString());
    }

    [Fact]
    public void ProductionStartup_RejectsEnabledVnpayWithoutCredentialsAndSandboxOptIn()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Deployment:Tier"] = "production",
            ["Payment:Vnpay:Enabled"] = "true",
            ["VNPay:TmnCode"] = "merchant",
            ["VNPay:HashSecret"] = "",
            ["VNPay:BaseUrl"] = "https://sandbox.vnpayment.vn/paymentv2/vpcpay.html"
        }).Build();

        var error = Assert.Throws<InvalidOperationException>(() =>
            Program.ValidateRuntimeConfiguration(configuration, new ProductionHostEnvironment()));

        Assert.Contains("VNPay:HashSecret must be set to a non-default secret.", error.Message);
        Assert.Contains("Payment:AllowSandboxInProduction=true", error.Message);
    }

    [Theory]
    [InlineData(true, false, null)]
    [InlineData(false, true, "false")]
    [InlineData(true, true, "false")]
    public void ProductionStartup_RejectsSandboxWithoutOptIn(bool paypalSandbox, bool vnpaySandbox, string? allowSandbox)
    {
        var configuration = SandboxProductionConfiguration(paypalSandbox, vnpaySandbox, allowSandbox);
        var error = Assert.Throws<InvalidOperationException>(() =>
            Program.ValidateRuntimeConfiguration(configuration, new ProductionHostEnvironment()));
        Assert.Contains("Payment:AllowSandboxInProduction=true", error.Message);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ProductionStartup_AcceptsSandboxWithExplicitOptIn(bool paypalSandbox, bool vnpaySandbox)
    {
        Program.ValidateRuntimeConfiguration(
            SandboxProductionConfiguration(paypalSandbox, vnpaySandbox, "true"), new ProductionHostEnvironment());
    }

    [Theory]
    [InlineData("PayPal:ClientSecret", "", "PayPal:ClientSecret must be set")]
    [InlineData("PayPal:WebhookId", "", "PayPal:WebhookId must be set")]
    [InlineData("VNPay:HashSecret", "", "VNPay:HashSecret must be set")]
    [InlineData("PayPal:BaseUrl", "http://api-m.sandbox.paypal.com", "PayPal:BaseUrl must be an HTTPS")]
    [InlineData("VNPay:BaseUrl", "http://sandbox.vnpayment.vn", "Enabled VNPay requires an absolute HTTPS")]
    [InlineData("Payment:SimulateWebhook:Enabled", "true", "Payment:SimulateWebhook:Enabled must be false")]
    public void ProductionStartup_SandboxOptInPreservesOtherGuards(string setting, string value, string expectedError)
    {
        var configuration = SandboxProductionConfiguration(true, true, "true");
        configuration[setting] = value;
        var error = Assert.Throws<InvalidOperationException>(() =>
            Program.ValidateRuntimeConfiguration(configuration, new ProductionHostEnvironment()));
        Assert.Contains(expectedError, error.Message);
    }

    private static IConfiguration SandboxProductionConfiguration(bool paypalSandbox, bool vnpaySandbox, string? allowSandbox)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return ProductionConfiguration(new Dictionary<string, string?>
        {
            ["Ticketing:Qr:Keys:0:Kid"] = "sandbox-test",
            ["Ticketing:Qr:Keys:0:PrivateKeyPem"] = key.ExportPkcs8PrivateKeyPem(),
            ["Ticketing:Qr:Keys:0:Status"] = "Active",
            ["Payment:AllowSandboxInProduction"] = allowSandbox,
            ["PayPal:ClientId"] = "synthetic-client",
            ["PayPal:ClientSecret"] = "synthetic-secret",
            ["PayPal:BaseUrl"] = paypalSandbox ? "https://api-m.sandbox.paypal.com" : "https://api-m.paypal.com",
            ["Payment:Vnpay:Enabled"] = vnpaySandbox.ToString(),
            ["VNPay:TmnCode"] = "synthetic-merchant",
            ["VNPay:HashSecret"] = "synthetic-hash-secret",
            ["VNPay:BaseUrl"] = "https://sandbox.vnpayment.vn/paymentv2/vpcpay.html"
        });
    }

    [Theory]
    [InlineData("Production", "production")]
    [InlineData("Staging", "staging")]
    public void Startup_RejectsLoadTestPaymentStubOutsideDevelopment(string environmentName, string tier)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Deployment:Tier"] = tier,
            ["Payment:LoadTestStub:Enabled"] = "true"
        }).Build();

        var error = Assert.Throws<InvalidOperationException>(() =>
            Program.ValidateRuntimeConfiguration(configuration,
                new ProductionHostEnvironment { EnvironmentName = environmentName }));

        Assert.Contains("Payment:LoadTestStub:Enabled requires ASPNETCORE_ENVIRONMENT=Development", error.Message);
    }

    [Fact]
    public void Startup_AllowsLoadTestPaymentStubOnlyForExplicitDevelopmentTier()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Deployment:Tier"] = "development",
            ["Payment:LoadTestStub:Enabled"] = "true"
        }).Build();

        Program.ValidateRuntimeConfiguration(configuration,
            new ProductionHostEnvironment { EnvironmentName = Environments.Development });
    }

    [Fact]
    public void Startup_RejectsLoadTestStubWithSimulatedWebhookEnabled()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Deployment:Tier"] = "development",
            ["Payment:LoadTestStub:Enabled"] = "true",
            ["Payment:SimulateWebhook:Enabled"] = "true"
        }).Build();

        var error = Assert.Throws<InvalidOperationException>(() =>
            Program.ValidateRuntimeConfiguration(configuration,
                new ProductionHostEnvironment { EnvironmentName = Environments.Development }));

        Assert.Contains("Payment:SimulateWebhook:Enabled=false", error.Message);
    }

    [Fact]
    public void ProductionStartup_AcceptsFileOnlyQrKey_AndSignsVerifiableTokens()
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"ticketing-qr-{Guid.NewGuid():N}.pem");
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        File.WriteAllText(path, key.ExportPkcs8PrivateKeyPem());
        try
        {
            var configuration = ProductionConfiguration(new Dictionary<string, string?>
            {
                ["Ticketing:Qr:Keys:0:Kid"] = "file-key",
                ["Ticketing:Qr:Keys:0:PrivateKeyFile"] = path,
                // When both sources are configured, the file wins.
                ["Ticketing:Qr:Keys:0:PrivateKeyPem"] = "malformed-pem"
            });

            AssertProductionQrKeyWorks(configuration);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ProductionStartup_AcceptsPemOnlyQrKey_AndSignsVerifiableTokens()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var configuration = ProductionConfiguration(new Dictionary<string, string?>
        {
            ["Ticketing:Qr:Keys:0:Kid"] = "pem-key",
            ["Ticketing:Qr:Keys:0:PrivateKeyPem"] = key.ExportPkcs8PrivateKeyPem()
        });

        AssertProductionQrKeyWorks(configuration);
    }

    [Fact]
    public void ProductionStartup_RejectsMissingQrKey()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            Program.ValidateRuntimeConfiguration(ProductionConfiguration(), new ProductionHostEnvironment()));

        Assert.Contains("Ticketing:Qr key ring is invalid", error.Message);
        Assert.Contains("No QR signing key configured", error.Message);
    }

    [Fact]
    public void ProductionStartup_RejectsMalformedQrPem()
    {
        var configuration = ProductionConfiguration(new Dictionary<string, string?>
        {
            ["Ticketing:Qr:Keys:0:Kid"] = "bad-pem",
            ["Ticketing:Qr:Keys:0:PrivateKeyPem"] = "not-a-private-key"
        });

        var error = Assert.Throws<InvalidOperationException>(() =>
            Program.ValidateRuntimeConfiguration(configuration, new ProductionHostEnvironment()));

        Assert.Contains("Ticketing:Qr key ring is invalid", error.Message);
        Assert.Contains("unreadable private key", error.Message);
    }

    [Fact]
    public void ProductionStartup_RejectsMissingOrEmptyQrFileWithoutPemFallback()
    {
        var directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"ticketing-qr-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var path = System.IO.Path.Combine(directory, "missing.pem");
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var validPem = key.ExportPkcs8PrivateKeyPem();
        try
        {
            var values = new Dictionary<string, string?>
            {
                ["Ticketing:Qr:Keys:0:Kid"] = "file-precedence",
                ["Ticketing:Qr:Keys:0:PrivateKeyFile"] = path,
                ["Ticketing:Qr:Keys:0:PrivateKeyPem"] = validPem
            };

            AssertQrFileRejected(values);

            File.WriteAllText(path, string.Empty);
            AssertQrFileRejected(values);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ProductionStartup_RejectsMultipleActiveQrKeys()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pem = key.ExportPkcs8PrivateKeyPem();
        var configuration = ProductionConfiguration(new Dictionary<string, string?>
        {
            ["Ticketing:Qr:Keys:0:Kid"] = "active-a",
            ["Ticketing:Qr:Keys:0:PrivateKeyPem"] = pem,
            ["Ticketing:Qr:Keys:1:Kid"] = "active-b",
            ["Ticketing:Qr:Keys:1:PrivateKeyPem"] = pem
        });

        var error = Assert.Throws<InvalidOperationException>(() =>
            Program.ValidateRuntimeConfiguration(configuration, new ProductionHostEnvironment()));

        Assert.Contains("Exactly one QR key must be Active; found 2", error.Message);
    }

    [Fact]
    public void ProductionStartup_RejectsDuplicateQrKeyIds()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pem = key.ExportPkcs8PrivateKeyPem();
        var configuration = ProductionConfiguration(new Dictionary<string, string?>
        {
            ["Ticketing:Qr:Keys:0:Kid"] = "duplicate",
            ["Ticketing:Qr:Keys:0:PrivateKeyPem"] = pem,
            ["Ticketing:Qr:Keys:1:Kid"] = "duplicate",
            ["Ticketing:Qr:Keys:1:PrivateKeyPem"] = pem,
            ["Ticketing:Qr:Keys:1:Status"] = nameof(QrKeyStatus.Retired),
            ["Ticketing:Qr:Keys:1:NotAfter"] = DateTimeOffset.UtcNow.AddDays(1).ToString("O")
        });

        var error = Assert.Throws<InvalidOperationException>(() =>
            Program.ValidateRuntimeConfiguration(configuration, new ProductionHostEnvironment()));

        Assert.Contains("Duplicate QR key kid 'duplicate'", error.Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ProductionStartup_PrivilegedMfaRequirement_DoesNotDisableMfaFeatureGuard(
        bool requireForPrivilegedActions)
    {
        var configuration = ProductionConfiguration(new Dictionary<string, string?>
        {
            ["Identity:Mfa:Enabled"] = "false",
            ["Identity:Mfa:RequireForPrivilegedActions"] = requireForPrivilegedActions.ToString()
        });

        var error = Assert.Throws<InvalidOperationException>(() =>
            Program.ValidateRuntimeConfiguration(configuration, new ProductionHostEnvironment()));

        Assert.Contains("Identity:Mfa:Enabled must be true outside Development.", error.Message);
    }

    [Fact]
    public void ProductionStartup_AllowsOptionalPrivilegedMfa_WithMfaFeatureEnabled()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var configuration = ProductionConfiguration(new Dictionary<string, string?>
        {
            ["Identity:Mfa:RequireForPrivilegedActions"] = "false",
            ["Ticketing:Qr:Keys:0:Kid"] = "optional-privileged-mfa",
            ["Ticketing:Qr:Keys:0:PrivateKeyPem"] = key.ExportPkcs8PrivateKeyPem()
        });

        AssertProductionQrKeyWorks(configuration);
    }

    private static void AssertQrFileRejected(Dictionary<string, string?> qrSettings)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            Program.ValidateRuntimeConfiguration(ProductionConfiguration(qrSettings), new ProductionHostEnvironment()));

        Assert.Contains("Ticketing:Qr key ring is invalid", error.Message);
        Assert.Contains("unreadable private key", error.Message);
    }

    private static void AssertProductionQrKeyWorks(IConfiguration configuration)
    {
        Program.ValidateRuntimeConfiguration(configuration, new ProductionHostEnvironment());

        var options = Options.Create(configuration.GetSection(QrSigningOptions.SectionName).Get<QrSigningOptions>()!);
        var ring = new QrKeyRing(options);
        var signed = new TicketQrSigner(ring, options).Sign(
            Guid.NewGuid(), Guid.NewGuid(), 1, DateTimeOffset.UtcNow.AddHours(1));

        Assert.Equal(TicketQrVerificationOutcome.Valid,
            TicketQrVerifier.Verify(signed.Token, ring.VerificationKeys(), options.Value.Issuer, options.Value.Audience).Outcome);
    }

    private static IConfiguration ProductionConfiguration(Dictionary<string, string?>? qrSettings = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Deployment:Tier"] = "production",
            ["GIT_SHA"] = new string('a', 40),
            ["Identity:Mfa:Enabled"] = "true",
            ["ReverseProxy:KnownProxies:0"] = "127.0.0.2",
            ["ConnectionStrings:Postgres"] = "Host=postgres;Database=ticketing;Username=ticketing_app;Password=synthetic-db-password",
            ["AuthServer:MachineClientSecret"] = "synthetic-machine-secret",
            ["Notification:Email:ApiKey"] = "synthetic-email-key",
            ["PayPal:WebhookId"] = "WH-SYNTHETIC",
            ["PayPal:BaseUrl"] = "https://api-m.paypal.com",
            ["Jwt:RequireHttpsMetadata"] = "true",
            ["Jwt:Authority"] = "https://identity.example.test/",
            ["AuthServer:Issuer"] = "https://api.example.test/",
            ["AuthServer:AllowedRedirectUris:0"] = "https://app.example.test/auth/callback",
            ["Cors:AllowedOrigins:0"] = "https://app.example.test",
            ["Identity:BootstrapAdminEmail"] = "admin@example.test",
            ["Ticketing:Qr:Issuer"] = "https://api.example.test/",
            ["Ticketing:Qr:Audience"] = "ticketing-admission"
        };

        if (qrSettings is not null)
            foreach (var setting in qrSettings)
                settings[setting.Key] = setting.Value;

        return new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
    }

    // ------------------------------------------------------------------
    // 1. Tạo lần đầu trả approval URL và lưu lại để đọc lại được
    // ------------------------------------------------------------------

    [Fact]
    public async Task FirstAttempt_Returns201_WithApprovalUrl_PersistedOnTheAttempt()
    {
        _provider.CheckoutRedirectUrl = "https://www.sandbox.paypal.com/checkoutnow?token=PP-FIRST";
        var orderId = await SeedOrderAsync();

        var response = await CheckoutAsync(BuyerId, orderId, "key-1");
        var body = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("https://www.sandbox.paypal.com/checkoutnow?token=PP-FIRST",
            body.GetProperty("redirectUrl").GetString());
        Assert.Equal("Pending", body.GetProperty("status").GetString());
        Assert.Equal(1, _provider.CheckoutCalls);

        var attempt = await ReadAttemptAsync(body.GetProperty("attemptId").GetGuid());
        Assert.Equal("https://www.sandbox.paypal.com/checkoutnow?token=PP-FIRST", attempt.ProviderApprovalUrl);
        Assert.Equal(PaymentStatus.Pending, attempt.Status);
        Assert.Null(attempt.PaidAt);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        var providerFee = await db.ProviderFeeRecords.SingleAsync(x => x.PaymentAttemptId == attempt.Id);
        Assert.Equal(ProviderFeeStatus.Unknown, providerFee.Status);
        Assert.Null(providerFee.AmountMinor);
        Assert.Null(providerFee.Source);
        Assert.Null(providerFee.ReferenceId);
    }

    // ------------------------------------------------------------------
    // 2. Replay cùng key → đúng attempt cũ, đúng URL cũ, KHÔNG gọi provider lần nữa
    // ------------------------------------------------------------------

    [Fact]
    public async Task ReplayWithSameKey_ReturnsStoredUrl_WithoutNewAttemptOrCheckout()
    {
        _provider.CheckoutRedirectUrl = "https://www.sandbox.paypal.com/checkoutnow?token=PP-REPLAY";
        var orderId = await SeedOrderAsync();

        var first = await ReadJsonAsync(await CheckoutAsync(BuyerId, orderId, "key-1"));
        var second = await ReadJsonAsync(await CheckoutAsync(BuyerId, orderId, "key-1"));

        Assert.Equal(first.GetProperty("attemptId").GetGuid(), second.GetProperty("attemptId").GetGuid());
        Assert.Equal(first.GetProperty("redirectUrl").GetString(), second.GetProperty("redirectUrl").GetString());
        Assert.Equal("https://www.sandbox.paypal.com/checkoutnow?token=PP-REPLAY",
            second.GetProperty("redirectUrl").GetString());
        // Không tạo checkout thứ hai ở PayPal, không tạo attempt thứ hai ở DB.
        Assert.Equal(1, _provider.CheckoutCalls);
        Assert.Equal(1, await CountAttemptsAsync(orderId));
    }

    // ------------------------------------------------------------------
    // 3. Key MỚI khi attempt còn Pending (quay lại checkout sau reload) → tiếp tục
    //    đúng approval, KHÔNG 409 payment_attempt_active
    // ------------------------------------------------------------------

    [Fact]
    public async Task NewKeyWhileAttemptPending_ResumesSameApproval_InsteadOfBlockingTheBuyer()
    {
        _provider.CheckoutRedirectUrl = "https://www.sandbox.paypal.com/checkoutnow?token=PP-RESUME";
        var orderId = await SeedOrderAsync();

        var first = await ReadJsonAsync(await CheckoutAsync(BuyerId, orderId, "key-1"));
        var response = await CheckoutAsync(BuyerId, orderId, "key-after-reload");
        var body = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(first.GetProperty("attemptId").GetGuid(), body.GetProperty("attemptId").GetGuid());
        Assert.Equal("https://www.sandbox.paypal.com/checkoutnow?token=PP-RESUME",
            body.GetProperty("redirectUrl").GetString());
        // KHÔNG gọi PayPal tạo checkout mới, KHÔNG đổi amount của attempt đã có.
        Assert.Equal(1, _provider.CheckoutCalls);
        Assert.Equal(1, await CountAttemptsAsync(orderId));
        var attempt = await ReadAttemptAsync(first.GetProperty("attemptId").GetGuid());
        Assert.Equal(AmountMinor, attempt.AmountMinor);
        Assert.Equal(Currency, attempt.Currency);
    }

    [Fact]
    public async Task NewKeyWhileAttemptPending_DoesNotLeakOrMutateAnotherBuyersOrder()
    {
        _provider.CheckoutRedirectUrl = "https://www.sandbox.paypal.com/checkoutnow?token=PP-OWNER";
        var orderId = await SeedOrderAsync(BuyerId);
        var mine = await ReadJsonAsync(await CheckoutAsync(BuyerId, orderId, "key-1"));

        // Buyer khác gửi key mới cho đơn KHÔNG PHẢI của họ.
        var response = await CheckoutAsync(OtherBuyerId, orderId, "key-other");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var body = await ReadJsonAsync(response);
        Assert.False(body.TryGetProperty("redirectUrl", out _));
        Assert.False(body.TryGetProperty("providerReference", out _));
        Assert.False(body.TryGetProperty("attemptId", out _));

        // Buyer khác dùng lại đúng key của chủ order cũng không replay được URL nào.
        var replay = await CheckoutAsync(OtherBuyerId, orderId, "key-1");
        Assert.Equal(HttpStatusCode.NotFound, replay.StatusCode);
        var replayBody = await ReadJsonAsync(replay);
        Assert.False(replayBody.TryGetProperty("redirectUrl", out _));

        // Attempt của chủ order vẫn nguyên vẹn và không bị đổi.
        Assert.Equal(1, _provider.CheckoutCalls);
        Assert.Equal(1, await CountAttemptsAsync(orderId));
        var attempt = await ReadAttemptAsync(mine.GetProperty("attemptId").GetGuid());
        Assert.Equal(BuyerId, attempt.ActorId);
        Assert.Equal("https://www.sandbox.paypal.com/checkoutnow?token=PP-OWNER", attempt.ProviderApprovalUrl);
    }

    [Fact]
    public async Task AnotherBuyer_CannotCaptureWithTheOwnersProviderToken()
    {
        _provider.CheckoutRedirectUrl = "https://www.sandbox.paypal.com/checkoutnow?token=PP-OWNER";
        var orderId = await SeedOrderAsync(BuyerId);
        var mine = await ReadJsonAsync(await CheckoutAsync(BuyerId, orderId, "key-1"));
        var providerToken = mine.GetProperty("providerReference").GetString()!;

        // Buyer khác dùng đúng token provider của chủ order: tra cứu attempt đã scope theo
        // actor nên 404 và không chạm được vào attempt của người khác.
        var response = await CaptureAsync(OtherBuyerId, providerToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var attempt = await ReadAttemptAsync(mine.GetProperty("attemptId").GetGuid());
        Assert.Equal(PaymentStatus.Pending, attempt.Status);
        Assert.Null(attempt.ProviderTransactionReference);
        Assert.Equal(BuyerId, attempt.ActorId);
    }

    // ------------------------------------------------------------------
    // 4. Attempt Pending KHÔNG có approval URL → 409 rõ ràng, không bịa URL, không Paid
    // ------------------------------------------------------------------

    [Fact]
    public async Task PendingAttemptWithoutStoredUrl_Returns409_NeverInventsUrl_AndKeepsOrderUnpaid()
    {
        var orderId = await SeedOrderAsync();
        // Attempt có trước khi cột ProviderApprovalUrl tồn tại, hoặc tiến trình chết giữa
        // chừng: Pending nhưng không có URL dùng lại được.
        await SeedAttemptAsync(orderId, BuyerId, "key-legacy", PaymentStatus.Pending,
            approvalUrl: null, expiresAt: DateTime.UtcNow.AddMinutes(10));

        var response = await CheckoutAsync(BuyerId, orderId, "key-legacy");
        var body = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("approval_url_unavailable", body.GetProperty("error").GetString());
        Assert.False(body.TryGetProperty("redirectUrl", out _));
        Assert.Equal(0, _provider.CheckoutCalls);

        var order = await ReadOrderAsync(orderId);
        Assert.Equal(OrderStatus.PendingPayment, order.Status);
        Assert.Null(order.PaidAt);
        var attempt = await ReadAttemptAsync(body.GetProperty("attemptId").GetGuid());
        Assert.Equal(PaymentStatus.Pending, attempt.Status);
        Assert.Null(attempt.PaidAt);
    }

    [Fact]
    public async Task PendingAttemptWithoutStoredUrl_NewKeyAlso409_NotAnUnknownUrl()
    {
        var orderId = await SeedOrderAsync();
        await SeedAttemptAsync(orderId, BuyerId, "key-legacy", PaymentStatus.Pending,
            approvalUrl: null, expiresAt: DateTime.UtcNow.AddMinutes(10));

        var response = await CheckoutAsync(BuyerId, orderId, "brand-new-key");
        var body = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("approval_url_unavailable", body.GetProperty("error").GetString());
        Assert.Equal(0, _provider.CheckoutCalls);
        Assert.Equal(1, await CountAttemptsAsync(orderId));
    }

    // ------------------------------------------------------------------
    // 5. Attempt đã hết hạn / đã trả / đã hoàn tiền → URL null, KHÔNG tạo checkout mới
    // ------------------------------------------------------------------

    [Theory]
    [InlineData(PaymentStatus.Expired)]
    [InlineData(PaymentStatus.Paid)]
    [InlineData(PaymentStatus.Refunded)]
    public async Task UnusableAttempt_Returns200WithNullUrl_AndNeverCallsProvider(PaymentStatus status)
    {
        var orderId = await SeedOrderAsync();
        await SeedAttemptAsync(orderId, BuyerId, "key-terminal", status,
            approvalUrl: "https://www.sandbox.paypal.com/checkoutnow?token=PP-STALE",
            expiresAt: DateTime.UtcNow.AddMinutes(10));

        var response = await CheckoutAsync(BuyerId, orderId, "key-terminal");
        var body = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("redirectUrl").ValueKind);
        Assert.Equal(status.ToString(), body.GetProperty("status").GetString());
        Assert.Equal(0, _provider.CheckoutCalls);
        Assert.Equal(1, await CountAttemptsAsync(orderId));
    }

    [Fact]
    public async Task ExpiredPendingAttempt_IsNotResumed_AndOrderIsNotPayable()
    {
        var orderId = await SeedOrderAsync();
        await SeedAttemptAsync(orderId, BuyerId, "key-old", PaymentStatus.Pending,
            approvalUrl: "https://www.sandbox.paypal.com/checkoutnow?token=PP-OLD",
            expiresAt: DateTime.UtcNow.AddMinutes(-1));

        var response = await CheckoutAsync(BuyerId, orderId, "key-old");
        var body = await ReadJsonAsync(response);

        // Attempt hết hạn ⇒ approval URL cũ không còn hiệu lực: trả null, đẩy buyer về
        // đọc trạng thái đơn thay vì đẩy lại vào PayPal.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("redirectUrl").ValueKind);
        Assert.Equal(0, _provider.CheckoutCalls);
    }

    // ------------------------------------------------------------------
    // 6. Lỗi provider: không trả URL hoặc đánh Paid; retry dùng lại request key
    // ------------------------------------------------------------------

    [Fact]
    public async Task ProviderFailure_KeepsAttemptPendingForSameKeyRetry_Returns502()
    {
        var orderId = await SeedOrderAsync();
        _provider.CheckoutFailure = new HttpRequestException("provider unavailable");

        var response = await CheckoutAsync(BuyerId, orderId, "key-fail");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.False(response.IsSuccessStatusCode);
        Assert.Equal(1, _provider.CheckoutCalls);
        var attempt = Assert.Single(await ReadAttemptsAsync(orderId));
        Assert.Equal(PaymentStatus.Pending, attempt.Status);
        Assert.StartsWith("checkout-", attempt.ProviderRequestId);
        Assert.Equal("checkout_creation_outcome_unknown", attempt.ReconciliationNote);
        Assert.Null(attempt.ProviderApprovalUrl);
        Assert.Null(attempt.PaidAt);
        var order = await ReadOrderAsync(orderId);
        Assert.Equal(OrderStatus.PendingPayment, order.Status);
    }

    // ------------------------------------------------------------------
    // 7. Attempt Pending của provider KHÁC không được trả như thể là PayPal
    // ------------------------------------------------------------------

    [Fact]
    public async Task PendingVnpayAttempt_ReportsThatProviderBlocks_NotApprovalUrlUnavailable()
    {
        var orderId = await SeedOrderAsync();
        // Buyer đã mở phiên VNPay rồi đổi ý chọn PayPal. Attempt VNPay KHÔNG có
        // ProviderApprovalUrl (URL của nó dựng lại được từ ProviderReference), nên nếu
        // lọc thiếu provider, endpoint sẽ đẩy nó vào AttemptResponse và buyer nhận
        // approval_url_unavailable — sai nguyên nhân, đồng thời che mất việc phiên
        // VNPay vẫn đang mở.
        await SeedAttemptAsync(orderId, BuyerId, "vnpay-key", PaymentStatus.Pending,
            approvalUrl: null, expiresAt: DateTime.UtcNow.AddMinutes(10), provider: "VNPay");

        var response = await CheckoutAsync(BuyerId, orderId, "paypal-key");
        var body = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("payment_attempt_active", body.GetProperty("error").GetString());
        Assert.Equal("VNPay", body.GetProperty("provider").GetString());
        Assert.False(body.TryGetProperty("redirectUrl", out _));
        Assert.False(body.TryGetProperty("attemptId", out _));
        // KHÔNG tạo PayPal attempt mới và KHÔNG gọi PayPal.
        Assert.Equal(0, _provider.CheckoutCalls);
        Assert.Equal(1, await CountAttemptsAsync(orderId));
    }

    [Fact]
    public async Task PendingVnpayAttempt_Expired_StillBlocks_AsAnActiveAttemptOfAnotherProvider()
    {
        var orderId = await SeedOrderAsync();
        await SeedAttemptAsync(orderId, BuyerId, "vnpay-key", PaymentStatus.Pending,
            approvalUrl: null, expiresAt: DateTime.UtcNow.AddMinutes(-1), provider: "VNPay");

        var response = await CheckoutAsync(BuyerId, orderId, "paypal-key");
        var body = await ReadJsonAsync(response);

        // Attempt Pending đã hết hạn vẫn giữ unique index Pending-theo-order, nên vẫn
        // phải chặn — nhưng phải chặn với thông điệp đúng, không phải URL hỏng.
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("payment_attempt_active", body.GetProperty("error").GetString());
        Assert.Equal("VNPay", body.GetProperty("provider").GetString());
        Assert.Equal(0, _provider.CheckoutCalls);
    }

    [Fact]
    public async Task PaypalAttemptOfAnotherBuyerOnTheOrder_IsNeverReturnedAsThisBuyersApproval()
    {
        var orderId = await SeedOrderAsync(BuyerId);
        // Dữ liệu bất thường: attempt Pending mang ActorId khác. Endpoint không được
        // dùng nó để trả approval URL — chủ order (actor này) vẫn phải bị chặn.
        await SeedAttemptAsync(orderId, OtherBuyerId, "stray-key", PaymentStatus.Pending,
            approvalUrl: "https://www.sandbox.paypal.com/checkoutnow?token=PP-STRAY",
            expiresAt: DateTime.UtcNow.AddMinutes(10), provider: "PayPal");

        var response = await CheckoutAsync(BuyerId, orderId, "paypal-key");
        var body = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("payment_attempt_active", body.GetProperty("error").GetString());
        Assert.False(body.TryGetProperty("redirectUrl", out _));
        Assert.Equal(0, _provider.CheckoutCalls);
    }

    // ------------------------------------------------------------------
    // 8. Cùng Idempotency-Key nhưng provider KHÁC — không phải replay
    // ------------------------------------------------------------------

    [Fact]
    public async Task KeyAlreadyUsedForVnpay_IsNotReplayedAsAPaypalApproval()
    {
        var orderId = await SeedOrderAsync();
        // Key đã bị dùng cho route VNPay. UNIQUE (ActorId, OrderId, IdempotencyKey) không
        // phân biệt provider nên nếu route PayPal replay thẳng attempt đó, buyer sẽ nhận
        // attemptId/status của provider khác kèm lỗi approval_url_unavailable sai nguyên nhân.
        await SeedAttemptAsync(orderId, BuyerId, "shared-key", PaymentStatus.Pending,
            approvalUrl: null, expiresAt: DateTime.UtcNow.AddMinutes(10), provider: "VNPay");

        var response = await CheckoutAsync(BuyerId, orderId, "shared-key");
        var body = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("idempotency_key_provider_mismatch", body.GetProperty("error").GetString());
        Assert.Equal("VNPay", body.GetProperty("provider").GetString());
        Assert.True(body.GetProperty("retryWithNewIdempotencyKey").GetBoolean());
        Assert.False(body.TryGetProperty("redirectUrl", out _));
        Assert.False(body.TryGetProperty("attemptId", out _));
        Assert.False(body.TryGetProperty("providerReference", out _));
        Assert.Equal(0, _provider.CheckoutCalls);
    }

    [Fact]
    public async Task KeyAlreadyUsedForVnpay_LetsTheBuyerRecoverWithANewKey()
    {
        var orderId = await SeedOrderAsync();
        // Attempt VNPay đã chết (Expired) nên không còn giữ chỗ Pending ⇒ key mới phải tạo
        // được phiên PayPal thật. Nếu chặn quá tay, buyer sẽ không có đường thanh toán.
        await SeedAttemptAsync(orderId, BuyerId, "shared-key", PaymentStatus.Expired,
            approvalUrl: null, expiresAt: DateTime.UtcNow.AddMinutes(-1), provider: "VNPay");
        _provider.CheckoutRedirectUrl = "https://www.sandbox.paypal.com/checkoutnow?token=PP-NEWKEY";

        var blocked = await CheckoutAsync(BuyerId, orderId, "shared-key");
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Equal("idempotency_key_provider_mismatch",
            (await ReadJsonAsync(blocked)).GetProperty("error").GetString());
        Assert.Equal(0, _provider.CheckoutCalls);

        var retried = await CheckoutAsync(BuyerId, orderId, "fresh-key");
        var body = await ReadJsonAsync(retried);

        Assert.Equal(HttpStatusCode.Created, retried.StatusCode);
        Assert.Equal("https://www.sandbox.paypal.com/checkoutnow?token=PP-NEWKEY",
            body.GetProperty("redirectUrl").GetString());
        Assert.Equal(1, _provider.CheckoutCalls);
    }

    [Fact]
    public async Task KeyAlreadyUsedForPaypal_IsNotTurnedIntoAVnpayUrl()
    {
        var orderId = await SeedOrderAsync();
        // Chiều ngược lại, nguy hiểm hơn: route VNPay sẽ dựng URL từ ProviderReference của
        // attempt PayPal và trả cho buyer một link chết kèm token của provider khác.
        await SeedAttemptAsync(orderId, BuyerId, "shared-key", PaymentStatus.Expired,
            approvalUrl: "https://www.sandbox.paypal.com/checkoutnow?token=PP-SHARED",
            expiresAt: DateTime.UtcNow.AddMinutes(-1), provider: "PayPal");

        var response = await VnpayAttemptAsync(BuyerId, orderId, "shared-key");
        var body = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("idempotency_key_provider_mismatch", body.GetProperty("error").GetString());
        Assert.Equal("PayPal", body.GetProperty("provider").GetString());
        Assert.True(body.GetProperty("retryWithNewIdempotencyKey").GetBoolean());
        Assert.False(body.TryGetProperty("redirectUrl", out _));
        Assert.False(body.TryGetProperty("attemptId", out _));
    }

    [Fact]
    public async Task SameKeyAndSameProvider_StillReplaysNormally()
    {
        _provider.CheckoutRedirectUrl = "https://www.sandbox.paypal.com/checkoutnow?token=PP-OWN";
        var orderId = await SeedOrderAsync();
        await SeedAttemptAsync(orderId, BuyerId, "my-key", PaymentStatus.Pending,
            approvalUrl: "https://www.sandbox.paypal.com/checkoutnow?token=PP-OWN",
            expiresAt: DateTime.UtcNow.AddMinutes(10), provider: "PayPal");

        var response = await CheckoutAsync(BuyerId, orderId, "my-key");
        var body = await ReadJsonAsync(response);

        // Ràng buộc provider KHÔNG được nuốt mất replay hợp lệ của chính provider đó.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("https://www.sandbox.paypal.com/checkoutnow?token=PP-OWN",
            body.GetProperty("redirectUrl").GetString());
        Assert.Equal(0, _provider.CheckoutCalls);
    }

    // ------------------------------------------------------------------
    // 9. Tiền tệ provider không hỗ trợ — chặn TRƯỚC khi tạo attempt
    // ------------------------------------------------------------------

    [Fact]
    public async Task UnsupportedCurrency_IsRejectedBeforeAnyAttemptOrProviderCall()
    {
        _provider.AcceptsVnd = false;
        var orderId = await SeedOrderAsync(currency: "VND");

        var response = await CheckoutAsync(BuyerId, orderId, "vnd-key");
        var body = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("currency_not_supported", body.GetProperty("error").GetString());
        Assert.Equal("PayPal", body.GetProperty("provider").GetString());
        Assert.Equal("VND", body.GetProperty("currency").GetString());
        // KHÔNG đốt idempotency key, KHÔNG tạo attempt rác, KHÔNG gọi provider — và cũng
        // không báo `retryWithNewIdempotencyKey` vì key mới cũng sẽ hỏng y hệt.
        Assert.False(body.TryGetProperty("retryWithNewIdempotencyKey", out _));
        Assert.Equal(0, _provider.CheckoutCalls);
        Assert.Equal(0, await CountAttemptsAsync(orderId));
    }

    [Fact]
    public async Task UnsupportedCurrency_LeavesTheOrderPayableAndUnpaid()
    {
        _provider.AcceptsVnd = false;
        var orderId = await SeedOrderAsync(currency: "VND");

        await CheckoutAsync(BuyerId, orderId, "vnd-key");

        var order = await ReadOrderAsync(orderId);
        Assert.Equal(OrderStatus.PendingPayment, order.Status);
        Assert.Null(order.PaidAt);
    }

    [Fact]
    public async Task SupportedCurrency_StillProceedsNormally()
    {
        var orderId = await SeedOrderAsync(currency: "USD");
        _provider.CheckoutRedirectUrl = "https://www.sandbox.paypal.com/checkoutnow?token=PP-USD";

        var response = await CheckoutAsync(BuyerId, orderId, "usd-key");
        var body = await ReadJsonAsync(response);

        // Guard phải KHÔNG chặn nhầm loại tiền tệ provider dùng được.
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("https://www.sandbox.paypal.com/checkoutnow?token=PP-USD",
            body.GetProperty("redirectUrl").GetString());
        Assert.Equal(1, _provider.CheckoutCalls);
    }

    [Fact]
    public async Task ZeroAmountOrder_IsRejectedBeforeCreatingPaymentAttempt()
    {
        var orderId = await SeedOrderAsync(currency: "USD", amountMinor: 0);

        var response = await CheckoutAsync(BuyerId, orderId, "zero-amount-key");
        var body = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("payment_amount_not_positive", body.GetProperty("error").GetString());
        Assert.Equal(0, _provider.CheckoutCalls);
        Assert.Equal(0, await CountAttemptsAsync(orderId));
    }

    [Fact]
    public void PayPalAdapter_DoesNotClaimToSupportVnd()
    {
        // Khoá lại bằng chứng 422 CURRENCY_NOT_SUPPORTED từ sandbox 2026-09-27: danh sách
        // trong PayPalAdapter phải khớp thực tế, không phải do ai đó gõ nhầm.
        var adapter = new PayPalAdapter(new UnusedHttpClientFactory(), Options.Create(new PayPalOptions()));

        Assert.False(adapter.SupportsCurrency("VND"));
        Assert.True(adapter.SupportsCurrency("USD"));
        Assert.True(adapter.SupportsCurrency("usd"));
        Assert.False(adapter.SupportsCurrency(""));
    }

    [Fact]
    public void ProductionRegistration_ResolvesPayPalAdapter_AndItRejectsVnd()
    {
        // Các test HTTP trong class này dùng ScriptedPaymentProvider, nên không đi qua
        // adapter thật. Test này dựng lại đúng đăng ký production để khép kín khoảng
        // trống composition: nếu ai đó đổi `IPaymentProvider` sang provider khác thì
        // guard VND thành vô hiệu và VND lọt xuống PayPal một lần nữa.
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["PayPal:BaseUrl"] = "https://api-m.sandbox.paypal.com",
                ["ConnectionStrings:Postgres"] = "Host=localhost;Database=unused;Username=u;Password=p"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging();
        services.AddPaymentModule(configuration);

        using var provider = services.BuildServiceProvider();
        var resolved = provider.GetRequiredService<IPaymentProvider>();

        Assert.IsType<PayPalAdapter>(resolved);
        Assert.False(resolved.SupportsCurrency("VND"));
    }

    /// <summary>SupportsCurrency không gọi HTTP; factory này không bao giờ được dùng.</summary>
    private sealed class UnusedHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => throw new InvalidOperationException("not used");
    }

    // ------------------------------------------------------------------
    // 10. Route VNPay cũng phải chặn tiền tệ nó không hỗ trợ, và chặn SỚM
    // ------------------------------------------------------------------
    // VNPay chỉ thanh toán VND và hợp đồng của nó nhân amountMinor × 100. Nếu endpoint
    // bỏ qua bước kiểm tra này thì một đơn USD sẽ bị gửi lên VNPay sai 100 lần tiền.

    [Fact]
    public async Task Vnpay_NonVndOrder_IsRejectedBeforeAnyAttemptOrProviderCall()
    {
        var orderId = await SeedOrderAsync(currency: "USD");

        var response = await VnpayAttemptAsync(BuyerId, orderId, "usd-vnpay-key");
        var body = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("currency_not_supported", body.GetProperty("error").GetString());
        Assert.Equal("VNPay", body.GetProperty("provider").GetString());
        Assert.Equal("USD", body.GetProperty("currency").GetString());
        // Không đốt key, không tạo attempt rác, không dựng URL — key mới cũng hỏng yệt
        // nên không được gợi ý thử lại.
        Assert.False(body.TryGetProperty("retryWithNewIdempotencyKey", out _));
        Assert.False(body.TryGetProperty("redirectUrl", out _));
        Assert.Equal(0, await CountAttemptsAsync(orderId));
    }

    [Fact]
    public async Task Vnpay_NonVndOrder_LeavesTheOrderPayableAndUnpaid()
    {
        var orderId = await SeedOrderAsync(currency: "EUR");

        await VnpayAttemptAsync(BuyerId, orderId, "eur-vnpay-key");

        var order = await ReadOrderAsync(orderId);
        Assert.Equal(OrderStatus.PendingPayment, order.Status);
        Assert.Null(order.PaidAt);
        Assert.Equal("EUR", order.Currency);
    }

    [Fact]
    public async Task Vnpay_ReplayingAnUnsupportedCurrencyAttempt_StaysRefused()
    {
        // Đơn USD đã có attempt VNPay Pending từ trước khi có guard. Nhánh replay phải
        // từ chối y hệt nhánh tạo mới, nếu không thì đường này vẫn dựng được URL hỏng.
        var orderId = await SeedOrderAsync(currency: "USD");
        await SeedAttemptAsync(orderId, BuyerId, "replay-usd-key", PaymentStatus.Pending,
            approvalUrl: null, expiresAt: DateTime.UtcNow.AddMinutes(10), provider: "VNPay", currency: "USD");

        var response = await VnpayAttemptAsync(BuyerId, orderId, "replay-usd-key");
        var body = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("currency_not_supported", body.GetProperty("error").GetString());
        Assert.Equal("USD", body.GetProperty("currency").GetString());
        Assert.False(body.TryGetProperty("redirectUrl", out _));
        // Attempt cũ vẫn còn nguyên — không bị xoá hay đổi trạng thái âm thầm.
        Assert.Equal(1, await CountAttemptsAsync(orderId));
    }

    [Fact]
    public async Task UnknownAttempt_BlocksNewAttemptsForBothProviders()
    {
        var orderId = await SeedOrderAsync();
        await SeedAttemptAsync(orderId, BuyerId, "unknown-key",
            PaymentStatus.UnknownPendingReconciliation, approvalUrl: null,
            expiresAt: DateTime.UtcNow.AddMinutes(10), provider: "PayPal");

        var paypal = await CheckoutAsync(BuyerId, orderId, "paypal-retry-key");
        var paypalBody = await ReadJsonAsync(paypal);
        var vnpay = await VnpayAttemptAsync(BuyerId, orderId, "vnpay-retry-key");
        var vnpayBody = await ReadJsonAsync(vnpay);

        Assert.Equal(HttpStatusCode.Conflict, paypal.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, vnpay.StatusCode);
        Assert.Equal("payment_pending_reconciliation", paypalBody.GetProperty("error").GetString());
        Assert.Equal("payment_pending_reconciliation", vnpayBody.GetProperty("error").GetString());
        Assert.Equal(0, _provider.CheckoutCalls);
        Assert.Equal(1, await CountAttemptsAsync(orderId));
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private static void ReplaceContext<TContext>(IServiceCollection services, string database)
        where TContext : DbContext
    {
        services.RemoveAll<DbContextOptions<TContext>>();
        services.RemoveAll<IDbContextOptionsConfiguration<TContext>>();
        services.AddDbContext<TContext>(options => options.UseInMemoryDatabase(database));
    }

    private async Task<HttpResponseMessage> VnpayAttemptAsync(Guid actor, Guid orderId, string key)
    {
        var client = await NewClientAsync(actor);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/payments/attempts")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { orderId }), Encoding.UTF8, "application/json")
        };
        request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        return await client.SendAsync(request);
    }

    private async Task<HttpResponseMessage> CaptureAsync(Guid actor, string orderToken)
    {
        var client = await NewClientAsync(actor);
        return await client.PostAsync("/api/payments/paypal/capture",
            new StringContent(JsonSerializer.Serialize(new { orderToken }), Encoding.UTF8, "application/json"));
    }

    private async Task<HttpClient> NewClientAsync(Guid actor)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var secret = await TestSessionFactory.CreateOidcSessionAsync(_factory, actor);
        var xsrf = await FetchXsrfTokenAsync(client);
        client.DefaultRequestHeaders.Add("Cookie", $"ticketing_session={secret}; XSRF-TOKEN={xsrf}");
        client.DefaultRequestHeaders.Add("X-XSRF-TOKEN", xsrf);
        return client;
    }

    private async Task<HttpResponseMessage> CheckoutAsync(Guid actor, Guid orderId, string key)
    {
        var client = await NewClientAsync(actor);
        using var request = new HttpRequestMessage(HttpMethod.Post, Path)
        {
            Content = new StringContent(JsonSerializer.Serialize(new { orderId }), Encoding.UTF8, "application/json")
        };
        request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        return await client.SendAsync(request);
    }

    private static async Task<string> FetchXsrfTokenAsync(HttpClient client)
    {
        var response = await client.GetAsync("/api/v1/session");
        var cookies = response.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.Select(c => c.Split(';')[0].Trim()).ToList()
            : [];
        var pair = cookies.FirstOrDefault(c =>
            c.StartsWith("XSRF-TOKEN=", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("XSRF-TOKEN cookie was not issued.");
        return Uri.UnescapeDataString(pair["XSRF-TOKEN=".Length..]);
    }

    private async Task<Guid> SeedOrderAsync(Guid actor = default, string currency = "VND", long amountMinor = AmountMinor)
    {
        var orderId = Guid.NewGuid();
        await using var scope = _factory.Services.CreateAsyncScope();
        var booking = scope.ServiceProvider.GetRequiredService<BookingDbContext>();
        booking.Orders.Add(LegacyZeroOrderSnapshot.Apply(new Order
        {
            Id = orderId, HoldId = Guid.NewGuid(), ActorId = actor == default ? BuyerId : actor,
            Status = OrderStatus.PendingPayment, AmountMinor = amountMinor, Currency = currency,
            CreatedAt = DateTime.UtcNow, ExpiresAt = DateTime.UtcNow.AddMinutes(15)
        }));
        await booking.SaveChangesAsync();
        return orderId;
    }

    private async Task SeedAttemptAsync(
        Guid orderId, Guid actor, string key, PaymentStatus status, string? approvalUrl, DateTime expiresAt,
        string provider = "PayPal", string currency = Currency)
    {
        var attemptId = Guid.NewGuid();
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
        db.PaymentAttempts.Add(new PaymentAttempt
        {
            Id = attemptId, OrderId = orderId, ActorId = actor, IdempotencyKey = key,
            Provider = provider,
            ProviderReference = $"{provider.ToUpperInvariant()}-ORDER-{attemptId:N}",
            ProviderApprovalUrl = approvalUrl, AmountMinor = AmountMinor, Currency = currency,
            Status = status, ExpiresAt = expiresAt, CreatedAt = DateTime.UtcNow.AddMinutes(-1),
            PaidAt = status == PaymentStatus.Paid ? DateTime.UtcNow.AddMinutes(-1) : null
        });
        await db.SaveChangesAsync();
    }

    private async Task<Order> ReadOrderAsync(Guid orderId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<BookingDbContext>()
            .Orders.AsNoTracking().SingleAsync(x => x.Id == orderId);
    }

    private async Task<PaymentAttempt> ReadAttemptAsync(Guid attemptId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PaymentDbContext>()
            .PaymentAttempts.AsNoTracking().SingleAsync(x => x.Id == attemptId);
    }

    private async Task<List<PaymentAttempt>> ReadAttemptsAsync(Guid orderId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PaymentDbContext>()
            .PaymentAttempts.AsNoTracking().Where(x => x.OrderId == orderId).ToListAsync();
    }

    private async Task<int> CountAttemptsAsync(Guid orderId) => (await ReadAttemptsAsync(orderId)).Count;

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        return string.IsNullOrWhiteSpace(text)
            ? default
            : JsonDocument.Parse(text).RootElement.Clone();
    }

    private sealed class ProductionHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "Ticketing.Api.Tests";
        public string ContentRootPath { get; set; } = Directory.GetCurrentDirectory();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
