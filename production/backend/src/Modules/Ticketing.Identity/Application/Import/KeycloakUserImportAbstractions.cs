namespace Ticketing.Identity.Application.Import;

public enum KeycloakImportMode
{
    DryRun = 0,
    Write = 1
}

/// <summary>Một user trong export Keycloak sau khi chuẩn hoá + lọc trùng file.</summary>
public sealed record KeycloakUserImportEntry(
    string Subject,
    string? Username,
    string NormalizedEmail,
    bool EmailVerified,
    bool Enabled,
    DateTimeOffset? CreatedAt);

/// <summary>State liên quan của một business user public (bảng users, ngoài schema auth).</summary>
public sealed record BusinessUserMatch(Guid UserId, string? Email, string? DisplayName, string? Status);

/// <summary>State của một auth user (schema auth, bảng users) theo legacy subject hoặc email.</summary>
public sealed record AuthUserState(
    Guid UserId,
    string? NormalizedEmail,
    string? LegacySubject,
    bool EmailConfirmed,
    bool PasswordResetRequired);

/// <summary>Snapshot DB cần cho validation trước write của cả file.</summary>
public sealed record KeycloakUserImportSnapshot(
    IReadOnlyDictionary<string, BusinessUserMatch> BusinessBySubject,
    IReadOnlyDictionary<string, AuthUserState> AuthByLegacySubject,
    IReadOnlyDictionary<string, AuthUserState> AuthByNormalizedEmail,
    IReadOnlySet<Guid> PendingResetUserIds);

public enum KeycloakUserWriteKind
{
    Insert,
    Update
}

/// <summary>Một thao tác write đã được quyết định từ plan (sau khi file hợp lệ).</summary>
public sealed record KeycloakUserWriteAction(
    KeycloakUserWriteKind Kind,
    Guid BusinessUserId,
    string Subject,
    string? Username,
    string NormalizedEmail,
    bool EmailVerified,
    bool Enabled,
    DateTimeOffset? CreatedAt,
    bool QueuePasswordReset);

public sealed record KeycloakUserImportReport(
    string Source,
    string Checksum,
    int SourceRowCount,
    int ValidRowCount,
    int DuplicateSubjectCount,
    int DuplicateEmailCount,
    int MissingBusinessUserCount,
    int EmailMismatchCount,
    int AuthEmailConflictCount,
    int PlannedInsertCount,
    int PlannedUpdateCount,
    int PlannedSkipCount,
    int AppliedCount,
    int QueuedCount,
    IReadOnlyList<string> BlockingErrors,
    string? Error = null,
    KeycloakUserImportReconcileResult? Reconcile = null)
{
    public bool Succeeded => Error is null && BlockingErrors.Count == 0;
}

public interface IKeycloakUserImportStore
{
    Task<KeycloakUserImportSnapshot> LoadSnapshotAsync(
        IReadOnlyList<string> subjects,
        IReadOnlyList<string> normalizedEmails,
        CancellationToken cancellationToken = default);

    /// <summary>Áp một batch action trong MỘT transaction (upsert auth users + outbox reset + audit).</summary>
    Task<KeycloakUserImportBatchResult> ApplyBatchAsync(
        IReadOnlyList<KeycloakUserWriteAction> actions,
        IReadOnlyList<string> resetTokens,
        CancellationToken cancellationToken = default);

    Task<KeycloakUserImportReconcileResult> ReconcileAsync(CancellationToken cancellationToken = default);
}

public sealed record KeycloakUserImportBatchResult(int AppliedCount, int QueuedCount);

/// <summary>Số liệu reconcile KHÔNG chứa PII: chỉ count + checksum digest.</summary>
public sealed record KeycloakUserImportReconcileResult(
    long AuthUserCount,
    long PublicUserCount,
    long PendingPasswordResetCount,
    string AuthUserDigest);

/// <summary>Sinh reset token DataProtection cho user vừa import (bọc UserManager).</summary>
public interface IKeycloakUserResetTokenGenerator
{
    Task<string> GenerateAsync(
        Guid userId,
        string normalizedEmail,
        string securityStamp,
        CancellationToken cancellationToken = default);
}

public interface IKeycloakUserImportService
{
    Task<KeycloakUserImportReport> ImportAsync(
        string filePath,
        KeycloakImportMode mode,
        int batchSize = 100,
        CancellationToken cancellationToken = default);
}
