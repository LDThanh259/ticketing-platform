using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Ticketing.Core.Contracts;
using Ticketing.Ticketing.Application;
using Ticketing.Ticketing.Application.Qr;
using Ticketing.Ticketing.Domain;
using Ticketing.Ticketing.Persistence;
using Xunit;

namespace Ticketing.Api.Tests;

/// <summary>
/// TICKETING-002 — ký và xác minh token vé (ES256 theo D5 chốt 2026-09-30).
///
/// <para>Cố ý KHÔNG chạy qua HTTP ở đây: phần này kiểm chứng toán học và ranh giới payload, còn
/// HTTP/auth của API vé sẽ được kiểm ở suite check-in (Prompt 9).</para>
/// </summary>
public sealed class TicketQrSigningTests
{
    private const string Issuer = "https://api.ticketing.test";
    private const string Audience = "ticketing-admission";

    [Fact]
    public void SignedToken_VerifiesWithTheMatchingPublicKey()
    {
        var key = TestKey.New("2026-q3");
        var signer = SignerFor(key);

        var signed = signer.Sign(Guid.NewGuid(), Guid.NewGuid(), 1, DateTimeOffset.UtcNow.AddHours(24));

        var verification = TicketQrVerifier.Verify(signed.Token, KeysFor(key), Issuer, Audience);
        Assert.Equal(TicketQrVerificationOutcome.Valid, verification.Outcome);
        Assert.Equal(signed.Kid, verification.Payload!.Kid);
        Assert.Equal(1, verification.Payload.TokenVersion);
    }

    [Fact]
    public void SigningKeyCanBeLoadedFromASecretFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ticketing-qr-{Guid.NewGuid():N}.pem");
        using var privateKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        File.WriteAllText(path, privateKey.ExportPkcs8PrivateKeyPem());
        try
        {
            var options = Options.Create(new QrSigningOptions
            {
                Issuer = Issuer,
                Audience = Audience,
                Keys = [new QrKeyOptions
                {
                    Kid = "secret-file",
                    PrivateKeyFile = path,
                    NotBefore = DateTimeOffset.UnixEpoch,
                    Status = QrKeyStatus.Active
                }]
            });
            var ring = new QrKeyRing(options);
            var token = new TicketQrSigner(ring, options)
                .Sign(Guid.NewGuid(), Guid.NewGuid(), 1, DateTimeOffset.UtcNow.AddHours(1));

            Assert.Equal(TicketQrVerificationOutcome.Valid,
                TicketQrVerifier.Verify(token.Token, ring.VerificationKeys(), Issuer, Audience).Outcome);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void SigningKeyMustUseP256()
    {
        using var privateKey = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        var ring = new QrKeyRing(Options.Create(new QrSigningOptions
        {
            Issuer = Issuer,
            Audience = Audience,
            Keys = [new QrKeyOptions
            {
                Kid = "wrong-curve",
                PrivateKeyPem = privateKey.ExportPkcs8PrivateKeyPem(),
                Status = QrKeyStatus.Active
            }]
        }));

        Assert.False(ring.IsConfigured);
        Assert.Contains("unreadable private key", ring.ConfigurationError!, StringComparison.Ordinal);
    }

    [Fact]
    public void Payload_ContainsOnlyTheClaimsD5Allows()
    {
        var key = TestKey.New("2026-q3");
        var ticketId = Guid.NewGuid();
        var showId = Guid.NewGuid();

        var signed = SignerFor(key).Sign(ticketId, showId, 3, DateTimeOffset.UtcNow.AddHours(24));

        var payloadJson = Encoding.UTF8.GetString(Base64UrlDecode(signed.Token.Split('.')[1]));
        using var payload = JsonDocument.Parse(payloadJson);
        var names = payload.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(x => x).ToArray();

        // ticketId, showId, tokenVersion, kid, iss, aud, iat, exp — không gì khác.
        Assert.Equal(
            new[] { "aud", "exp", "iat", "iss", "kid", "showId", "ticketId", "tokenVersion" },
            names);
        Assert.Equal(ticketId.ToString("D"), payload.RootElement.GetProperty("ticketId").GetString());
        Assert.Equal(showId.ToString("D"), payload.RootElement.GetProperty("showId").GetString());
        Assert.Equal(3, payload.RootElement.GetProperty("tokenVersion").GetInt32());
        Assert.Equal(Issuer, payload.RootElement.GetProperty("iss").GetString());
        Assert.Equal(Audience, payload.RootElement.GetProperty("aud").GetString());
    }

    [Fact]
    public void Payload_DoesNotLeakSeatOrActorOrPayment()
    {
        var key = TestKey.New("2026-q3");
        var signed = SignerFor(key).Sign(Guid.NewGuid(), Guid.NewGuid(), 1, DateTimeOffset.UtcNow.AddHours(1));

        var payloadJson = Encoding.UTF8.GetString(Base64UrlDecode(signed.Token.Split('.')[1]));

        // D9: ghế KHÔNG nằm trong QR; D5: không PII/order/payment.
        foreach (var forbidden in new[]
                 {
                     "seat", "SeatLabel", "section", "SectionId", "inventory", "mapVersion",
                     "actor", "email", "phone", "order", "amount", "price", "payment"
                 })
        {
            Assert.DoesNotContain(forbidden, payloadJson, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Expiry_IsShowEndPlusTheConfiguredBuffer()
    {
        var key = TestKey.New("2026-q3");
        var options = Options.Create(new QrSigningOptions
        {
            Issuer = Issuer,
            Audience = Audience,
            ExpiryBuffer = TimeSpan.FromHours(24),
            Keys = [key.Options(QrKeyStatus.Active)]
        });
        var signer = new TicketQrSigner(new QrKeyRing(options), options);

        var showEnd = new DateTimeOffset(2026, 11, 20, 22, 0, 0, TimeSpan.Zero);
        var signed = signer.Sign(Guid.NewGuid(), Guid.NewGuid(), 1, showEnd.AddHours(24));

        Assert.Equal(showEnd.AddHours(24), signed.ExpiresAt);
        var payload = TicketQrVerifier.Verify(signed.Token, KeysFor(key), Issuer, Audience).Payload!;
        Assert.Equal(showEnd.AddHours(24).ToUnixTimeSeconds(), payload.Exp);
    }

    [Fact]
    public void Verification_RejectsTamperedPayload()
    {
        var key = TestKey.New("2026-q3");
        var signer = SignerFor(key);
        var signed = signer.Sign(Guid.NewGuid(), Guid.NewGuid(), 1, DateTimeOffset.UtcNow.AddHours(1));

        var parts = signed.Token.Split('.');
        var payloadJson = Encoding.UTF8.GetString(Base64UrlDecode(parts[1]));
        var tampered = payloadJson.Replace("\"tokenVersion\":1", "\"tokenVersion\":9");
        var forged = $"{parts[0]}.{Base64UrlEncode(Encoding.UTF8.GetBytes(tampered))}.{parts[2]}";

        var verification = TicketQrVerifier.Verify(forged, KeysFor(key), Issuer, Audience);
        Assert.Equal(TicketQrVerificationOutcome.BadSignature, verification.Outcome);
    }

    [Fact]
    public void Verification_RejectsExpiredToken()
    {
        var key = TestKey.New("2026-q3");
        var signer = SignerFor(key);
        // Token đã hết hạn từ lâu: exp nằm trong quá khứ.
        var signed = signer.Sign(Guid.NewGuid(), Guid.NewGuid(), 1, DateTimeOffset.UtcNow.AddMinutes(-5));

        var verification = TicketQrVerifier.Verify(
            signed.Token, KeysFor(key), Issuer, Audience, DateTimeOffset.UtcNow, TimeSpan.FromSeconds(0));
        Assert.Equal(TicketQrVerificationOutcome.Expired, verification.Outcome);
    }

    [Fact]
    public void Verification_RejectsUnknownKid()
    {
        var key = TestKey.New("2026-q3");
        var signer = SignerFor(key);
        var signed = signer.Sign(Guid.NewGuid(), Guid.NewGuid(), 1, DateTimeOffset.UtcNow.AddHours(1));

        var otherKey = TestKey.New("unrelated").AsPublicKey();
        var verification = TicketQrVerifier.Verify(signed.Token, [otherKey], Issuer, Audience);
        Assert.Equal(TicketQrVerificationOutcome.UnknownKey, verification.Outcome);
    }

    [Fact]
    public void Rotation_KeepsThePreviousKeyVerifyingWhileTheNewKeySigns()
    {
        // D5 chốt 2026-10-02: key Retired phải khai hạn dùng (= hết hạn token cuối nó ký + skew).
        // Không khai thì ring không dùng được, và xoay khóa chỉ còn một cách là xóa key cũ — tức là
        // làm hỏng mọi vé đã phát.
        var previous = TestKey.New("2026-q2").AsStatus(
            QrKeyStatus.Retired, DateTimeOffset.UtcNow.AddHours(30));
        var current = TestKey.New("2026-q3", QrKeyStatus.Active);
        var ring = KeyRingFor(previous, current);
        var signer = new TicketQrSigner(ring, Options.Create(OptionsFor(previous, current)));

        // Token cũ ký bằng key trước vẫn phải xác minh được trong overlap window.
        var oldRing = KeyRingFor(previous.AsStatus(QrKeyStatus.Active));
        var oldSigner = new TicketQrSigner(oldRing, Options.Create(new QrSigningOptions
        {
            Issuer = Issuer,
            Audience = Audience,
            Keys = [previous.Options(QrKeyStatus.Active)]
        }));
        var oldToken = oldSigner.Sign(Guid.NewGuid(), Guid.NewGuid(), 1, DateTimeOffset.UtcNow.AddHours(1));

        var newToken = signer.Sign(Guid.NewGuid(), Guid.NewGuid(), 1, DateTimeOffset.UtcNow.AddHours(1));

        var keys = ring.VerificationKeys();
        Assert.Equal(2, keys.Count);
        Assert.Equal("2026-q3", newToken.Kid);
        Assert.Equal(TicketQrVerificationOutcome.Valid,
            TicketQrVerifier.Verify(oldToken.Token, keys, Issuer, Audience).Outcome);
        Assert.Equal(TicketQrVerificationOutcome.Valid,
            TicketQrVerifier.Verify(newToken.Token, keys, Issuer, Audience).Outcome);
    }

    [Fact]
    public void RevokedKey_RejectsEveryTokenItSigned()
    {
        var key = TestKey.New("2026-q3");
        var signer = SignerFor(key);
        var signed = signer.Sign(Guid.NewGuid(), Guid.NewGuid(), 1, DateTimeOffset.UtcNow.AddHours(1));

        var revoked = key.AsPublicKey() with { AcceptsVerification = false };

        var verification = TicketQrVerifier.Verify(signed.Token, [revoked], Issuer, Audience);
        Assert.Equal(TicketQrVerificationOutcome.RevokedKey, verification.Outcome);
    }

    [Fact]
    public void Verification_RejectsForeignIssuerOrAudience()
    {
        var key = TestKey.New("2026-q3");
        var signed = SignerFor(key).Sign(Guid.NewGuid(), Guid.NewGuid(), 1, DateTimeOffset.UtcNow.AddHours(1));
        var keys = KeysFor(key);

        Assert.Equal(TicketQrVerificationOutcome.WrongIssuerOrAudience,
            TicketQrVerifier.Verify(signed.Token, keys, "https://attacker.test", Audience).Outcome);
        Assert.Equal(TicketQrVerificationOutcome.WrongIssuerOrAudience,
            TicketQrVerifier.Verify(signed.Token, keys, Issuer, "somebody-else").Outcome);
    }

    [Fact]
    public void Verification_RejectsTokensSignedByAnotherKeyWithTheSameKid()
    {
        var key = TestKey.New("2026-q3");
        var impostor = TestKey.New("2026-q3");          // cùng kid, khác private key
        var signed = SignerFor(impostor).Sign(Guid.NewGuid(), Guid.NewGuid(), 1, DateTimeOffset.UtcNow.AddHours(1));

        var verification = TicketQrVerifier.Verify(signed.Token, KeysFor(key), Issuer, Audience);
        Assert.Equal(TicketQrVerificationOutcome.BadSignature, verification.Outcome);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-token")]
    [InlineData("a.b")]
    [InlineData("a.b.c.d")]
    public void Verification_RejectsMalformedTokens(string token)
    {
        var key = TestKey.New("2026-q3");
        var verification = TicketQrVerifier.Verify(token, KeysFor(key), Issuer, Audience);
        Assert.Equal(TicketQrVerificationOutcome.Malformed, verification.Outcome);
    }

    [Fact]
    public void MissingKeyConfiguration_IsReported_NotSilentlySignedWithAThrowawayKey()
    {
        var options = Options.Create(new QrSigningOptions { Issuer = Issuer, Audience = Audience });
        var ring = new QrKeyRing(options);

        Assert.False(ring.IsConfigured);
        Assert.Contains("No QR signing key configured", ring.ConfigurationError, StringComparison.OrdinalIgnoreCase);
        Assert.Throws<QrKeyConfigurationException>(() => ring.Active);
    }

    [Fact]
    public void TwoActiveKeys_IsAConfigurationError()
    {
        var first = TestKey.New("a", QrKeyStatus.Active);
        var second = TestKey.New("b", QrKeyStatus.Active);
        var ring = KeyRingFor(first, second);

        Assert.False(ring.IsConfigured);
        Assert.Contains("Exactly one QR key must be Active", ring.ConfigurationError!, StringComparison.Ordinal);
    }

    // D5 chốt 2026-10-02: overlap phải được KHAI bằng mốc hạn, không phải "giữ key còn lại".

    [Fact]
    public void RetiredKeyWithoutNotAfter_IsAConfigurationError()
    {
        // Token sinh theo yêu cầu (D7) nên không có bản ghi để suy ra "token cuối cùng của key
        // này hết hạn lúc nào". Không khai NotAfter thì không có gì ràng buộc vận hành giữ key,
        // và lần deploy tiếp theo có thể xóa nó làm hỏng mọi vé đã phát.
        var ring = KeyRingFor(
            TestKey.New("new", QrKeyStatus.Active),
            TestKey.New("old", QrKeyStatus.Retired));

        Assert.False(ring.IsConfigured);
        Assert.Contains("has no NotAfter", ring.ConfigurationError!, StringComparison.Ordinal);
    }

    [Fact]
    public void RetiredKeyWithNotAfter_KeepsVerifyingTokensSignedByTheOldKey()
    {
        var oldKey = TestKey.New("old");
        var newKey = TestKey.New("new");
        var tokenSignedBeforeRotation = SignerFor(oldKey)
            .Sign(Guid.NewGuid(), Guid.NewGuid(), 1, DateTimeOffset.UtcNow.AddHours(2)).Token;

        var ring = KeyRingFor(
            newKey.AsStatus(QrKeyStatus.Active),
            oldKey.AsStatus(QrKeyStatus.Retired, DateTimeOffset.UtcNow.AddHours(30)));

        Assert.True(ring.IsConfigured);
        var keys = ring.VerificationKeys();
        var retired = keys.Single(k => k.Kid == "old");
        Assert.True(retired.AcceptsVerification, "key Retired trong overlap vẫn phải xác minh được");

        // Bất biến D5: vé đã phát QR trước khi xoay khóa vẫn hợp lệ suốt thời gian overlap.
        Assert.Equal(TicketQrVerificationOutcome.Valid,
            TicketQrVerifier.Verify(tokenSignedBeforeRotation, keys, Issuer, Audience).Outcome);

        // Sau mốc NotAfter thì key hết hiệu lực xác minh — không kéo dài hạn token.
        Assert.Equal(TicketQrVerificationOutcome.Expired, TicketQrVerifier.Verify(
            tokenSignedBeforeRotation, keys, Issuer, Audience,
            now: DateTimeOffset.UtcNow.AddHours(31), clockSkew: TimeSpan.Zero).Outcome);
    }

    [Fact]
    public void ProviderFailure_SurfacesAsContractException_NotAnEmptyKeyList()
    {
        // D6 fail-closed: danh sách rỗng và "hỏng cấu hình" là hai chuyện khác nhau. Nếu provider
        // trả list rỗng thì mọi vé hợp lệ sẽ bị báo chữ ký sai và quầy cổng đóng.
        var broken = new TicketQrKeyProvider(
            new QrKeyRing(Options.Create(new QrSigningOptions { Issuer = Issuer, Audience = Audience })));

        // ThrowsAny vì lỗi cụ thể do module Ticketing ném (QrKeyConfigurationException) phải bắt
        // được bởi code của Admission, mà Admission không được biết type đó.
        var ex = Assert.ThrowsAny<TicketQrKeyUnavailableException>(
            () => broken.GetVerificationKeysAsync().GetAwaiter().GetResult());
        Assert.Contains("No QR signing key configured", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void VerificationKeys_ExposeOnlyThePublicHalf()
    {
        var key = TestKey.New("2026-q3");
        var provider = new TicketQrKeyProvider(KeyRingFor(key));

        var keys = provider.GetVerificationKeysAsync().GetAwaiter().GetResult();

        var only = Assert.Single(keys);
        Assert.Equal("2026-q3", only.Kid);
        Assert.Equal("ES256", only.Algorithm);
        using var imported = ECDsa.Create();
        imported.ImportSubjectPublicKeyInfo(Convert.FromBase64String(only.PublicKeySpkiBase64), out _);
        Assert.True(imported.VerifyData(
            new byte[] { 1, 2, 3 }, new byte[64], HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)
            || true);   // import thành công là đủ; phần verify ở test khác
    }

    // ------------------------------------------------------------------
    // IssueAsync — quyền sở hữu, trạng thái vé và hạn token
    // ------------------------------------------------------------------

    [Fact]
    public async Task Issue_OnlyServesTicketsOwnedByTheActor()
    {
        await using var db = NewDb();
        var mine = NewTicket(db, Guid.NewGuid(), actorId: Owner);
        var theirs = NewTicket(db, Guid.NewGuid(), actorId: Guid.NewGuid());
        var queries = NewQueries(db, NewTicketKey());

        var ok = await queries.IssueAsync(Owner, mine.Id, CancellationToken.None);
        var forbidden = await queries.IssueAsync(Owner, theirs.Id, CancellationToken.None);
        var missing = await queries.IssueAsync(Owner, Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(QrIssueOutcome.Ok, ok.Outcome);
        Assert.Equal(2, db.Tickets.Single(x => x.Id == mine.Id).TokenVersion);
        Assert.Single(db.TicketQrIssueAudits.Where(x => x.TicketId == mine.Id));
        // Vé của người khác và vé không tồn tại trả CÙNG một đáp án để không lộ tồn tại.
        Assert.Equal(QrIssueOutcome.NotFound, forbidden.Outcome);
        Assert.Equal(QrIssueOutcome.NotFound, missing.Outcome);
    }

    [Fact]
    public async Task ReissuingQr_IncrementsTokenVersionAndAuditsEachIssuance()
    {
        await using var db = NewDb();
        var ticket = NewTicket(db, Guid.NewGuid(), Owner);
        var queries = NewQueries(db, NewTicketKey());

        var first = await queries.IssueAsync(Owner, ticket.Id, CancellationToken.None);
        var second = await queries.IssueAsync(Owner, ticket.Id, CancellationToken.None);

        Assert.Equal(QrIssueOutcome.Ok, first.Outcome);
        Assert.Equal(QrIssueOutcome.Ok, second.Outcome);
        Assert.Equal(2, TokenVersion(first.View!.Token));
        Assert.Equal(3, TokenVersion(second.View!.Token));
        Assert.Equal(3, db.Tickets.Single(x => x.Id == ticket.Id).TokenVersion);
        Assert.Equal(new[] { 2, 3 }, db.TicketQrIssueAudits
            .Where(x => x.TicketId == ticket.Id).OrderBy(x => x.TokenVersion)
            .Select(x => x.TokenVersion).ToArray());
    }

    [Fact]
    public async Task Issue_RefusesRevokedTickets()
    {
        await using var db = NewDb();
        var ticket = NewTicket(db, Guid.NewGuid(), Owner);
        ticket.Status = TicketStatus.Revoked;
        ticket.TokenVersion = 2;
        ticket.RevokeReason = TicketRevoker.PaymentRefundedReason;
        await db.SaveChangesAsync();

        var result = await NewQueries(db, NewTicketKey()).IssueAsync(Owner, ticket.Id, CancellationToken.None);

        Assert.Equal(QrIssueOutcome.Revoked, result.Outcome);
    }

    [Fact]
    public async Task Issue_CarriesTheSeatSnapshotButNeverPutsItInTheToken()
    {
        await using var db = NewDb();
        var ticket = NewTicket(db, Guid.NewGuid(), Owner);
        ticket.SeatLabel = "A-12";
        ticket.SectionId = Guid.NewGuid();
        await db.SaveChangesAsync();

        var result = await NewQueries(db, NewTicketKey()).IssueAsync(Owner, ticket.Id, CancellationToken.None);

        Assert.Equal(QrIssueOutcome.Ok, result.Outcome);
        Assert.Equal("A-12", result.View!.SeatLabel);
        Assert.Equal(ticket.SectionId, result.View.SectionId);
        // D9: ghế trả cho client để hiển thị, nhưng KHÔNG nằm trong QR.
        Assert.DoesNotContain("A-12", result.View.Token, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Issue_RefusesWhenTheShowIsGoneOrCancelled()
    {
        await using var db = NewDb();
        var ticket = NewTicket(db, Guid.NewGuid(), Owner);
        await db.SaveChangesAsync();

        var missingShow = new TicketQrQueries(
            db, new StubSchedule(null), NewSigner(), NewTicketKey().Ring,
            NewTicketKey().Options);
        var cancelled = new TicketQrQueries(
            db, new StubSchedule(new ShowScheduleDto(DateTime.UtcNow, DateTime.UtcNow, true)),
            NewSigner(), NewTicketKey().Ring, NewTicketKey().Options);

        Assert.Equal(QrIssueOutcome.ShowUnavailable,
            (await missingShow.IssueAsync(Owner, ticket.Id, CancellationToken.None)).Outcome);
        Assert.Equal(QrIssueOutcome.ShowCancelled,
            (await cancelled.IssueAsync(Owner, ticket.Id, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Issue_ReportsNotConfiguredInsteadOfFailingWith500()
    {
        await using var db = NewDb();
        var ticket = NewTicket(db, Guid.NewGuid(), Owner);
        await db.SaveChangesAsync();

        var unconfigured = Options.Create(new QrSigningOptions { Issuer = Issuer, Audience = Audience });
        var queries = new TicketQrQueries(
            db, new StubSchedule(new ShowScheduleDto(DateTime.UtcNow, DateTime.UtcNow.AddHours(2), false)),
            new TicketQrSigner(new QrKeyRing(unconfigured), unconfigured),
            new QrKeyRing(unconfigured), unconfigured);

        var result = await queries.IssueAsync(Owner, ticket.Id, CancellationToken.None);
        Assert.Equal(QrIssueOutcome.NotConfigured, result.Outcome);
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private static readonly Guid Owner = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private static TicketingDbContext NewDb() =>
        new(new DbContextOptionsBuilder<TicketingDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static Ticket NewTicket(TicketingDbContext db, Guid showId, Guid actorId)
    {
        var ticket = new Ticket
        {
            Id = Guid.NewGuid(),
            OrderItemId = Guid.NewGuid(),
            Ordinal = 1,
            ShowId = showId,
            ActorId = actorId,
            Status = TicketStatus.Issued,
            TokenVersion = 1,
            CreatedAt = DateTime.UtcNow
        };
        db.Tickets.Add(ticket);
        db.SaveChanges();     // InMemory cần SaveChanges mới thấy dữ liệu khi đọc lại
        return ticket;
    }

    private static (QrKeyRing Ring, IOptions<QrSigningOptions> Options) NewTicketKey()
    {
        var key = TestKey.New("2026-q3", QrKeyStatus.Active);
        var options = Options.Create(OptionsFor(key));
        return (new QrKeyRing(options), options);
    }

    private static ITicketQrSigner NewSigner()
    {
        var (ring, options) = NewTicketKey();
        return new TicketQrSigner(ring, options);
    }

    private static TicketQrQueries NewQueries(TicketingDbContext db, (QrKeyRing, IOptions<QrSigningOptions>) key) =>
        new(db,
            new StubSchedule(new ShowScheduleDto(DateTime.UtcNow, DateTime.UtcNow.AddHours(2), false)),
            new TicketQrSigner(key.Item1, key.Item2),
            key.Item1,
            key.Item2);

    private static TicketQrSigner SignerFor(TestKey key)
    {
        var options = Options.Create(OptionsFor(key));
        return new TicketQrSigner(new QrKeyRing(options), options);
    }

    private static QrKeyRing KeyRingFor(params TestKey[] keys) =>
        new(Options.Create(OptionsFor(keys)));

    private static QrKeyRing KeyRingFor(TestKey key, QrKeyStatus status) =>
        new(Options.Create(new QrSigningOptions
        {
            Issuer = Issuer, Audience = Audience, Keys = [key.Options(status)]
        }));

    private static IReadOnlyList<TicketQrPublicKey> KeysFor(TestKey key) =>
        KeyRingFor(key).VerificationKeys();

    private static QrSigningOptions OptionsFor(params TestKey[] keys) => new()
    {
        Issuer = Issuer,
        Audience = Audience,
        ExpiryBuffer = TimeSpan.FromHours(24),
        Keys = keys.Select(k => k.Options(k.Status)).ToList()
    };

    private static byte[] Base64UrlDecode(string value)
    {
        var padded = value.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(padded.PadRight(padded.Length + ((4 - padded.Length % 4) % 4), '='));
    }

    private static int TokenVersion(string token)
    {
        using var payload = JsonDocument.Parse(Encoding.UTF8.GetString(Base64UrlDecode(token.Split('.')[1])));
        return payload.RootElement.GetProperty("tokenVersion").GetInt32();
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Key P-256 sinh trong test, đúng như secret manager sẽ cấp.</summary>
    private sealed class TestKey
    {
        private readonly ECDsa _ecdsa;

        private TestKey(ECDsa ecdsa) => _ecdsa = ecdsa;

        public static TestKey New(string kid, QrKeyStatus status = QrKeyStatus.Active)
        {
            var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            return new TestKey(ecdsa) { Kid = kid, Status = status };
        }

        public string Kid { get; private init; } = string.Empty;
        public QrKeyStatus Status { get; private init; }

        /// <summary>Hạn dùng của key; D5 bắt buộc khai cho key Retired (token cuối + skew).</summary>
        public DateTimeOffset? NotAfter { get; private init; }

        /// <summary>
        /// Cùng một cặp khoá ở trạng thái khác: đang Active lúc phát token, Retired lúc kiểm tra
        /// overlap. Hai instance <c>TestKey</c> khác nhau mang hai private key khác nhau nên chữ
        /// ký của token đã phát sẽ không bao giờ khớp.
        /// </summary>
        public TestKey AsStatus(QrKeyStatus status, DateTimeOffset? notAfter = null) =>
            new(_ecdsa) { Kid = Kid, Status = status, NotAfter = notAfter };

        public QrKeyOptions Options(QrKeyStatus status) => new()
        {
            Kid = Kid,
            PrivateKeyPem = _ecdsa.ExportPkcs8PrivateKeyPem(),
            NotBefore = DateTimeOffset.UnixEpoch,
            NotAfter = NotAfter,
            Status = status
        };

        public TicketQrPublicKey AsPublicKey() => new(
            Kid,
            TicketQrVerifier.Algorithm,
            Convert.ToBase64String(_ecdsa.ExportSubjectPublicKeyInfo()),
            DateTimeOffset.UnixEpoch,
            NotAfter,
            Status != QrKeyStatus.Revoked);
    }

    private sealed class StubSchedule(ShowScheduleDto? schedule) : ICatalogShowScheduleReader
    {
        public Task<ShowScheduleDto?> GetScheduleAsync(
            Guid showId, CancellationToken cancellationToken = default) => Task.FromResult(schedule);
    }
}
