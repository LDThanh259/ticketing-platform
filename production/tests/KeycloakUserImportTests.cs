using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Identity.Application.Import;
using Xunit;

namespace Ticketing.Api.Tests;

/// <summary>
/// IDENTITY-MIG-012 — Keycloak user import orchestration. The store is a fake so
/// the tests exercise dry-run/write/rerun/mismatch/partial-failure semantics
/// without Postgres; the Postgres SQL store is additionally reviewed + gated for
/// a real-DB run (xem report).
/// </summary>
public sealed class KeycloakUserImportTests
{
    private sealed class FakeAuth
    {
        public required Guid Id { get; init; }
        public required string? NormalizedEmail { get; set; }
        public required string? LegacySubject { get; set; }
        public bool EmailConfirmed { get; set; }
        public bool PasswordResetRequired { get; set; }
    }

    private sealed class FakeStore : IKeycloakUserImportStore
    {
        public Dictionary<string, Guid> BusinessBySubject { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string?> BusinessEmailBySubject { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, FakeAuth> AuthBySubject { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, FakeAuth> AuthByEmail { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<Guid> PendingResetUserIds { get; } = [];
        public List<KeycloakUserWriteAction> AppliedActions { get; } = [];
        public List<string> AppliedTokens { get; } = [];

        /// <summary>Sau khi apply tới phần tử thứ ThrowAfterApplied+1 (cumulative qua các batch) thì ném — mô phỏng failure giữa chừng.</summary>
        public int ThrowAfterApplied { get; set; } = -1;

        private int _appliedTotal;

        public void SeedBusinessUser(string subject, string? email) => BusinessBySubject[subject] = Guid.NewGuid();

        public Task<KeycloakUserImportSnapshot> LoadSnapshotAsync(
            IReadOnlyList<string> subjects,
            IReadOnlyList<string> normalizedEmails,
            CancellationToken cancellationToken = default)
        {
            var business = subjects
                .Where(BusinessBySubject.ContainsKey)
                .ToDictionary(
                    s => s,
                    s => new BusinessUserMatch(
                        BusinessBySubject[s],
                        BusinessEmailBySubject.GetValueOrDefault(s),
                        null,
                        "active"),
                    StringComparer.OrdinalIgnoreCase);

            var authBySubject = subjects
                .Where(AuthBySubject.ContainsKey)
                .ToDictionary(s => s, s => ToState(AuthBySubject[s]), StringComparer.OrdinalIgnoreCase);

            var authByEmail = normalizedEmails
                .Where(AuthByEmail.ContainsKey)
                .ToDictionary(e => e, e => ToState(AuthByEmail[e]), StringComparer.OrdinalIgnoreCase);

            return Task.FromResult(new KeycloakUserImportSnapshot(business, authBySubject, authByEmail, PendingResetUserIds));
        }

        public Task<KeycloakUserImportBatchResult> ApplyBatchAsync(
            IReadOnlyList<KeycloakUserWriteAction> actions,
            IReadOnlyList<string> resetTokens,
            CancellationToken cancellationToken = default)
        {
            var applied = 0;
            var queued = 0;
            for (var i = 0; i < actions.Count; i++)
            {
                if (ThrowAfterApplied >= 0 && _appliedTotal >= ThrowAfterApplied)
                {
                    throw new InvalidOperationException("Simulated store failure mid-batch.");
                }

                var action = actions[i];
                var auth = new FakeAuth
                {
                    Id = action.BusinessUserId,
                    NormalizedEmail = action.NormalizedEmail,
                    LegacySubject = action.Subject,
                    EmailConfirmed = action.EmailVerified,
                    PasswordResetRequired = true
                };
                AuthBySubject[action.Subject] = auth;
                AuthByEmail[action.NormalizedEmail] = auth;
                AppliedActions.Add(action);

                var token = i < resetTokens.Count ? resetTokens[i] : string.Empty;
                if (action.QueuePasswordReset && !string.IsNullOrEmpty(token))
                {
                    PendingResetUserIds.Add(action.BusinessUserId);
                    AppliedTokens.Add(token);
                    queued++;
                }

                applied++;
                _appliedTotal++;
            }

            return Task.FromResult(new KeycloakUserImportBatchResult(applied, queued));
        }

        public Task<KeycloakUserImportReconcileResult> ReconcileAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new KeycloakUserImportReconcileResult(AuthBySubject.Count, BusinessBySubject.Count, PendingResetUserIds.Count, "abc"));

        private static AuthUserState ToState(FakeAuth auth) =>
            new(auth.Id, auth.NormalizedEmail, auth.LegacySubject, auth.EmailConfirmed, auth.PasswordResetRequired);
    }

    private sealed class FakeResetTokenGenerator : IKeycloakUserResetTokenGenerator
    {
        public Task<string> GenerateAsync(Guid userId, string normalizedEmail, string securityStamp, CancellationToken cancellationToken = default) =>
            Task.FromResult($"reset-token-{securityStamp}");
    }

    private static (FakeStore Store, KeycloakUserImportService Service) CreateService()
    {
        var store = new FakeStore();
        var service = new KeycloakUserImportService(store, new FakeResetTokenGenerator(), NullLogger<KeycloakUserImportService>.Instance);
        return (store, service);
    }

    private static string WriteTempFile(string json)
    {
        var path = Path.Combine(Path.GetTempPath(), $"keycloak-import-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, json);
        return path;
    }

    private static string BuildExport(params (string Subject, string Email)[] users)
    {
        var rows = string.Join(",\n", users.Select(u =>
            $$"""{"subject":"{{u.Subject}}","email":"{{u.Email}}","emailVerified":true,"enabled":true}"""));
        return $$"""{"format":"keycloak-user-export","version":1,"users":[{{rows}}]}""";
    }

    // ------------------------------------------------------------------ parser

    [Fact]
    public void Parser_AcceptsValidExport_AndProducesStableChecksum()
    {
        var json = BuildExport(("s1", "alice@example.com"), ("s2", "bob@example.com"));

        var doc = KeycloakUserImportParser.Parse(json);

        Assert.Empty(doc.Errors);
        Assert.Equal(2, doc.Rows.Count);
        Assert.Equal(KeycloakUserImportParser.ComputeChecksum(doc.Rows), doc.Checksum);
        Assert.False(string.IsNullOrWhiteSpace(doc.Checksum));
    }

    [Fact]
    public void Parser_RejectsFieldsOutsideAllowlist_AtTopLevelAndRowLevel()
    {
        var unknownTop = KeycloakUserImportParser.Parse(
            """{"format":"keycloak-user-export","version":1,"passwordHash":["x"],"users":[]}""");
        Assert.Contains(unknownTop.Errors, e => e.Contains("outside the allowlist", StringComparison.OrdinalIgnoreCase));

        var unknownRow = KeycloakUserImportParser.Parse(
            """{"version":1,"users":[{"subject":"s1","email":"a@b.co","credentialData":"x"}]}""");
        Assert.Contains(unknownRow.Errors, e => e.Contains("outside the allowlist", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Parser_RejectsUnsupportedVersion()
    {
        var doc = KeycloakUserImportParser.Parse("""{"version":99,"users":[]}""");
        Assert.NotEmpty(doc.Errors);
    }

    [Fact]
    public void Parser_ReportsInvalidEmail_WithoutEchoingRawAddress()
    {
        var doc = KeycloakUserImportParser.Parse("""{"version":1,"users":[{"subject":"s1","email":"not-an-email"}]}""");
        Assert.Contains(doc.Errors, e => e.Contains("not a valid email"));
        Assert.DoesNotContain("not-an-email", string.Join(" ", doc.Errors));
    }

    // ------------------------------------------------------------------ service

    [Fact]
    public async Task DryRun_ReportsPlan_ButWritesNothing()
    {
        var (store, service) = CreateService();
        store.SeedBusinessUser("s1", null);
        store.SeedBusinessUser("s2", null);
        var path = WriteTempFile(BuildExport(("s1", "a@example.com"), ("s2", "b@example.com")));

        try
        {
            var report = await service.ImportAsync(path, KeycloakImportMode.DryRun);

            Assert.True(report.Succeeded);
            Assert.Equal(2, report.ValidRowCount);
            Assert.Equal(2, report.PlannedInsertCount);
            Assert.Equal(0, report.AppliedCount);
            Assert.Empty(store.AppliedActions);
            Assert.Empty(store.AppliedTokens);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Write_InsertsAuthUsers_AndQueuesForcedReset()
    {
        var (store, service) = CreateService();
        store.SeedBusinessUser("s1", null);
        store.SeedBusinessUser("s2", null);
        var path = WriteTempFile(BuildExport(("s1", "a@example.com"), ("s2", "b@example.com")));

        try
        {
            var report = await service.ImportAsync(path, KeycloakImportMode.Write);

            Assert.True(report.Succeeded);
            Assert.Equal(2, report.AppliedCount);
            Assert.Equal(2, report.QueuedCount);
            Assert.Equal(2, store.AppliedActions.Count);
            Assert.All(store.AppliedActions, a => Assert.True(a.QueuePasswordReset));
            Assert.All(store.AppliedActions, a => Assert.False(string.IsNullOrWhiteSpace(a.NormalizedEmail)));
            Assert.Equal(2, store.PendingResetUserIds.Count);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Rerun_SameFile_IsIdempotent_AndDoesNotQueueDuplicateEmails()
    {
        var (store, service) = CreateService();
        store.SeedBusinessUser("s1", null);
        var path = WriteTempFile(BuildExport(("s1", "a@example.com")));

        try
        {
            var first = await service.ImportAsync(path, KeycloakImportMode.Write);
            var second = await service.ImportAsync(path, KeycloakImportMode.Write);

            Assert.True(first.Succeeded);
            Assert.Equal(1, first.AppliedCount);
            Assert.Equal(1, first.QueuedCount);

            Assert.True(second.Succeeded);
            Assert.Equal(1, second.PlannedSkipCount);
            Assert.Equal(0, second.AppliedCount);
            Assert.Equal(0, second.QueuedCount);
            Assert.Single(store.AppliedActions);
            Assert.Single(store.AppliedTokens);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task CompletedUser_IsNotReQueued_OnRerun()
    {
        var (store, service) = CreateService();
        var businessId = Guid.NewGuid();
        store.BusinessBySubject["s1"] = businessId;
        store.PendingResetUserIds.Clear();
        store.AuthBySubject["s1"] = new FakeAuth
        {
            Id = businessId,
            NormalizedEmail = "a@example.com",
            LegacySubject = "s1",
            EmailConfirmed = true,
            PasswordResetRequired = false // đã reset xong
        };
        store.AuthByEmail["a@example.com"] = store.AuthBySubject["s1"];
        var path = WriteTempFile(BuildExport(("s1", "a@example.com")));

        try
        {
            var report = await service.ImportAsync(path, KeycloakImportMode.Write);

            Assert.True(report.Succeeded);
            Assert.Equal(1, report.PlannedSkipCount);
            Assert.Equal(0, report.AppliedCount);
            Assert.Empty(store.AppliedTokens);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task MissingBusinessUser_StopsBeforeWrite()
    {
        var (store, service) = CreateService();
        var path = WriteTempFile(BuildExport(("unknown-subject", "ghost@example.com")));

        try
        {
            var report = await service.ImportAsync(path, KeycloakImportMode.Write);

            Assert.False(report.Succeeded);
            Assert.Equal(1, report.MissingBusinessUserCount);
            Assert.Equal(0, report.AppliedCount);
            Assert.Empty(store.AppliedActions);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task DuplicateEmailInFile_StopsBeforeWrite()
    {
        var (store, service) = CreateService();
        store.SeedBusinessUser("s1", null);
        store.SeedBusinessUser("s2", null);
        var path = WriteTempFile(BuildExport(("s1", "same@example.com"), ("s2", "SAME@example.com")));

        try
        {
            var report = await service.ImportAsync(path, KeycloakImportMode.Write);

            Assert.False(report.Succeeded);
            Assert.Equal(1, report.DuplicateEmailCount);
            Assert.Equal(0, report.AppliedCount);
            Assert.Empty(store.AppliedActions);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task EmailMismatch_AgainstBusinessUser_StopsBeforeWrite()
    {
        var (store, service) = CreateService();
        var id = Guid.NewGuid();
        store.BusinessBySubject["s1"] = id;
        store.BusinessEmailBySubject["s1"] = "different@example.com";
        var path = WriteTempFile(BuildExport(("s1", "new@example.com")));

        try
        {
            var report = await service.ImportAsync(path, KeycloakImportMode.Write);

            Assert.False(report.Succeeded);
            Assert.Equal(1, report.EmailMismatchCount);
            Assert.Equal(0, report.AppliedCount);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task PartialFailure_ReportsError_WithAppliedCount_AndKeepsRunIdempotent()
    {
        var (store, service) = CreateService();
        for (var i = 0; i < 5; i++)
        {
            store.SeedBusinessUser($"s{i}", null);
        }
        store.ThrowAfterApplied = 2; // batch 1 (2 users) OK, batch 2 ném
        var path = WriteTempFile(BuildExport(
            ("s0", "u0@example.com"),
            ("s1", "u1@example.com"),
            ("s2", "u2@example.com"),
            ("s3", "u3@example.com"),
            ("s4", "u4@example.com")));

        try
        {
            var report = await service.ImportAsync(path, KeycloakImportMode.Write, batchSize: 2);

            Assert.False(report.Succeeded);
            Assert.NotNull(report.Error);
            Assert.True(report.AppliedCount > 0);

            // Rerun sau khi sửa nguyên nhân: các user đã queue (batch đầu) được
            // skip, phần còn lại hoàn tất — tổng số email reset không bị gửi trùng.
            store.ThrowAfterApplied = -1;
            var rerun = await service.ImportAsync(path, KeycloakImportMode.Write, batchSize: 2);

            Assert.True(rerun.Succeeded);
            Assert.Equal(3, rerun.AppliedCount);
            Assert.Equal(3, rerun.QueuedCount);
            Assert.Equal(5, store.AppliedTokens.Count);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
