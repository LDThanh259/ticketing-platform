using System.Security.Cryptography;
using Microsoft.Extensions.Logging;

namespace Ticketing.Identity.Application.Import;

/// <summary>
/// Orchestrator cho IDENTITY-MIG-012: dry-run/validate trước, write theo batch
/// nhỏ, mỗi batch một transaction, rerun idempotent (state + outbox pending
/// guard) và không bao giờ nhập password. Chỉ ghi khi cả file hợp lệ.
/// </summary>
public sealed class KeycloakUserImportService(
    IKeycloakUserImportStore store,
    IKeycloakUserResetTokenGenerator resetTokens,
    ILogger<KeycloakUserImportService> logger) : IKeycloakUserImportService
{
    private const int DefaultBatchSize = 100;

    public async Task<KeycloakUserImportReport> ImportAsync(
        string filePath,
        KeycloakImportMode mode,
        int batchSize = DefaultBatchSize,
        CancellationToken cancellationToken = default)
    {
        var report = await ImportCoreAsync(filePath, mode, batchSize, cancellationToken);
        logger.LogInformation(
            "Keycloak user import {Mode} finished for {File}. Source={SourceRowCount} Valid={Valid} Insert={Insert} Update={Update} Skip={Skip} Queued={Queued} Applied={Applied} Errors={ErrorCount} Succeeded={Succeeded} Checksum={Checksum}",
            mode, filePath, report.SourceRowCount, report.ValidRowCount, report.PlannedInsertCount,
            report.PlannedUpdateCount, report.PlannedSkipCount, report.QueuedCount, report.AppliedCount,
            report.BlockingErrors.Count, report.Succeeded, report.Checksum);
        return report;
    }

    private async Task<KeycloakUserImportReport> ImportCoreAsync(
        string filePath,
        KeycloakImportMode mode,
        int batchSize,
        CancellationToken cancellationToken)
    {
        string json;
        try
        {
            json = await File.ReadAllTextAsync(filePath, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return EmptyReport(filePath, $"Cannot read import file: {ex.Message}");
        }

        var document = KeycloakUserImportParser.Parse(json, filePath);
        if (document.Errors.Count > 0)
        {
            return EmptyReport(filePath, $"Import file rejected: {string.Join(" ", document.Errors)}");
        }

        if (document.Rows.Count == 0)
        {
            return EmptyReport(filePath, "Import file contains no users.");
        }

        var effectiveBatchSize = batchSize > 0 ? batchSize : DefaultBatchSize;

        // File-level duplicates (subject or normalized email xuất hiện >1 lần).
        var duplicateSubjects = new List<string>();
        var duplicateEmails = new List<string>();
        var uniqueEntries = Deduplicate(document.Rows, duplicateSubjects, duplicateEmails);

        var blocking = new List<string>();
        if (duplicateSubjects.Count > 0)
        {
            blocking.Add($"Duplicate subject in file: {duplicateSubjects.Count} duplicate(s).");
        }
        if (duplicateEmails.Count > 0)
        {
            blocking.Add($"Duplicate email in file: {duplicateEmails.Count} duplicate(s).");
        }

        // Malformed-but-parsed rows never reach the DB either.
        var malformed = uniqueEntries
            .Where(e => string.IsNullOrWhiteSpace(e.Subject) || !LooksLikeEmail(e.NormalizedEmail))
            .ToList();
        if (malformed.Count > 0)
        {
            blocking.Add($"Invalid subject/email rows: {malformed.Count} row(s).");
            uniqueEntries = uniqueEntries.Except(malformed).ToList();
        }

        var snapshot = await store.LoadSnapshotAsync(
            uniqueEntries.Select(e => e.Subject).ToList(),
            uniqueEntries.Select(e => e.NormalizedEmail).ToList(),
            cancellationToken);

        var inserts = new List<KeycloakUserWriteAction>();
        var updates = new List<KeycloakUserWriteAction>();
        var missingCount = 0;
        var emailMismatchCount = 0;
        var authConflictCount = 0;
        var skipCount = 0;

        foreach (var entry in uniqueEntries)
        {
            if (!snapshot.BusinessBySubject.TryGetValue(entry.Subject, out var business))
            {
                missingCount++;
                continue;
            }

            if (business.Email is { Length: > 0 } && !string.Equals(business.Email, entry.NormalizedEmail, StringComparison.OrdinalIgnoreCase))
            {
                emailMismatchCount++;
                blocking.Add($"Email mismatch for subject {RedactSubject(entry.Subject)}.");
                continue;
            }

            var existingAuth = snapshot.AuthByLegacySubject.GetValueOrDefault(entry.Subject);
            if (existingAuth is null
                && snapshot.AuthByNormalizedEmail.TryGetValue(entry.NormalizedEmail, out var emailAuth))
            {
                // auth.users đã có người khác giữ email này (khác business id hoặc
                // khác legacy subject) — không tự ý force reset/đè; cần owner.
                authConflictCount++;
                blocking.Add($"Auth email already taken for subject {RedactSubject(entry.Subject)}.");
                continue;
            }

            if (existingAuth is null)
            {
                inserts.Add(new KeycloakUserWriteAction(
                    KeycloakUserWriteKind.Insert, business.UserId, entry.Subject, entry.Username,
                    entry.NormalizedEmail, entry.EmailVerified, entry.Enabled, entry.CreatedAt,
                    QueuePasswordReset: true));
                continue;
            }

            var emailChanged = !string.Equals(existingAuth.NormalizedEmail, entry.NormalizedEmail, StringComparison.Ordinal);
            var confirmedChanged = existingAuth.EmailConfirmed != entry.EmailVerified;
            var previouslyCompleted = !existingAuth.PasswordResetRequired;

            if (!emailChanged && !confirmedChanged && previouslyCompleted)
            {
                // Đã reset xong và dữ liệu không đổi — không quấy rầy lại.
                skipCount++;
                continue;
            }

            var pending = snapshot.PendingResetUserIds.Contains(business.UserId);
            if (!emailChanged && !confirmedChanged && existingAuth.PasswordResetRequired && pending)
            {
                // Đang chờ reset, đã queue — idempotent rerun, không gửi lại.
                skipCount++;
                continue;
            }

            updates.Add(new KeycloakUserWriteAction(
                KeycloakUserWriteKind.Update, business.UserId, entry.Subject, entry.Username,
                entry.NormalizedEmail, entry.EmailVerified, entry.Enabled, entry.CreatedAt,
                QueuePasswordReset: emailChanged || confirmedChanged || previouslyCompleted || !pending));
        }

        if (missingCount > 0)
        {
            blocking.Add($"{missingCount} user(s) without a matching business user (external_subject).");
        }

        var report = new KeycloakUserImportReport(
            filePath,
            document.Checksum,
            SourceRowCount: document.Rows.Count,
            ValidRowCount: uniqueEntries.Count,
            DuplicateSubjectCount: duplicateSubjects.Count,
            DuplicateEmailCount: duplicateEmails.Count,
            MissingBusinessUserCount: missingCount,
            EmailMismatchCount: emailMismatchCount,
            AuthEmailConflictCount: authConflictCount,
            PlannedInsertCount: inserts.Count,
            PlannedUpdateCount: updates.Count,
            PlannedSkipCount: skipCount,
            AppliedCount: 0,
            QueuedCount: 0,
            BlockingErrors: blocking);

        var reportWithReconcile = await WithReconcileAsync(report, cancellationToken);
        if (mode == KeycloakImportMode.DryRun || !reportWithReconcile.Succeeded)
        {
            return reportWithReconcile;
        }

        return await WriteAsync(reportWithReconcile, inserts, updates, effectiveBatchSize, cancellationToken);
    }

    private async Task<KeycloakUserImportReport> WriteAsync(
        KeycloakUserImportReport plan,
        List<KeycloakUserWriteAction> inserts,
        List<KeycloakUserWriteAction> updates,
        int batchSize,
        CancellationToken cancellationToken)
    {
        var actions = inserts.Concat(updates).ToList();
        var applied = 0;
        var queued = 0;
        try
        {
            foreach (var chunk in actions.Chunk(batchSize))
            {
                // Sinh stamp + reset token TRƯỚC khi ghi để token khớp stamp lưu DB.
                var tokens = new List<string?>(chunk.Length);
                foreach (var action in chunk)
                {
                    string? token = null;
                    if (action.QueuePasswordReset)
                    {
                        token = await resetTokens.GenerateAsync(
                            action.BusinessUserId, action.NormalizedEmail, NewSecurityStamp(), cancellationToken);
                    }
                    tokens.Add(token);
                }

                var result = await store.ApplyBatchAsync(
                    chunk,
                    tokens.Select(t => t ?? string.Empty).ToList(),
                    cancellationToken);
                applied += result.AppliedCount;
                queued += result.QueuedCount;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Keycloak user import write failed after {Applied} applied / {Queued} queued.", applied, queued);
            return plan with { AppliedCount = applied, QueuedCount = queued, Error = "Import write failed; prior batches are committed and the run is idempotent (rerun safe)." };
        }

        return await WithReconcileAsync(plan with { AppliedCount = applied, QueuedCount = queued }, cancellationToken);
    }

    private async Task<KeycloakUserImportReport> WithReconcileAsync(
        KeycloakUserImportReport report,
        CancellationToken cancellationToken)
    {
        if (!report.Succeeded)
        {
            return report;
        }

        try
        {
            return report with { Reconcile = await store.ReconcileAsync(cancellationToken) };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Reconciliation query failed; counts omitted from import report.");
            return report;
        }
    }

    private static List<KeycloakUserImportEntry> Deduplicate(
        IReadOnlyList<KeycloakUserImportRow> rows,
        List<string> duplicateSubjects,
        List<string> duplicateEmails)
    {
        var seenSubjects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenEmails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unique = new List<KeycloakUserImportEntry>(rows.Count);
        foreach (var row in rows)
        {
            var isNewSubject = seenSubjects.Add(row.Subject);
            var isNewEmail = seenEmails.Add(row.Email);
            if (!isNewSubject)
            {
                duplicateSubjects.Add(row.Subject);
            }
            if (!isNewEmail)
            {
                duplicateEmails.Add(row.Email);
            }
            if (isNewSubject && isNewEmail)
            {
                unique.Add(new KeycloakUserImportEntry(
                    row.Subject, row.Username, row.Email, row.EmailVerified, row.Enabled, row.CreatedAt));
            }
        }
        return unique;
    }

    private static string NewSecurityStamp()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private static bool LooksLikeEmail(string email) =>
        email.Contains('@') && !email.StartsWith('@') && !email.EndsWith('@');

    private static string RedactSubject(string subject) =>
        subject.Length <= 8 ? "***" : $"{subject[..4]}…{subject[^4..]}";

    private static KeycloakUserImportReport EmptyReport(string source, string error) =>
        new(
            source,
            Checksum: "",
            SourceRowCount: 0,
            ValidRowCount: 0,
            DuplicateSubjectCount: 0,
            DuplicateEmailCount: 0,
            MissingBusinessUserCount: 0,
            EmailMismatchCount: 0,
            AuthEmailConflictCount: 0,
            PlannedInsertCount: 0,
            PlannedUpdateCount: 0,
            PlannedSkipCount: 0,
            AppliedCount: 0,
            QueuedCount: 0,
            BlockingErrors: [],
            Error: error);
}
