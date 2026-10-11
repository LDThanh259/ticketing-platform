using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Ticketing.Admission.Domain;
using Ticketing.Admission.Persistence;
using Ticketing.Admission.Application.Qr;
using Ticketing.Core.Contracts;
using Ticketing.Infrastructure.Persistence;

namespace Ticketing.Admission.Application;

public sealed record OfflineBundleTicket(Guid TicketId, int TokenVersion, string? SeatLabel, Guid? SectionId);

public sealed record OfflineCheckInBundleResponse(
    Guid BundleId,
    Guid StaffUserId,
    Guid ShowId,
    Guid GateId,
    DateTime AssignmentValidFrom,
    DateTime IssuedAt,
    DateTime ExpiresAt,
    string Issuer,
    string Audience,
    IReadOnlyList<TicketQrPublicKey> PublicKeys,
    IReadOnlyList<OfflineBundleTicket> Tickets);

public sealed class OfflineCheckInBundleService(
    AdmissionDbContext db,
    GateStore gates,
    ITicketOfflineSnapshotReader tickets,
    ITicketQrKeyProvider keys,
    IOptions<AdmissionQrOptions> qrOptions,
    TimeProvider timeProvider)
{
    public const int ScanLifetimeHours = 12;

    public async Task<OfflineCheckInBundleResponse?> CreateAsync(
        Guid staffUserId, Guid showId, Guid gateId, CancellationToken ct)
    {
        var issuedAt = await ReadDatabaseNowAsync(ct);
        var assignment = await db.Assignments.AsNoTracking().Where(x =>
                x.StaffUserId == staffUserId && x.ShowId == showId && x.GateId == gateId &&
                x.Permission == AdmissionPermissions.CheckInExecute && x.RevokedAt == null &&
                x.ValidFrom <= issuedAt && (x.ValidUntil == null || x.ValidUntil > issuedAt))
            .OrderByDescending(x => x.ValidFrom).FirstOrDefaultAsync(ct);
        if (assignment is null || await gates.ResolveAsync(showId, gateId, ct) != GateLookup.Usable)
            return null;

        var issued = await tickets.GetIssuedForShowAsync(showId, ct);
        var checkedIn = await db.CheckIns.AsNoTracking()
            .Where(x => x.ShowId == showId)
            .Select(x => x.TicketId)
            .ToHashSetAsync(ct);
        var snapshots = issued.Where(x => !checkedIn.Contains(x.TicketId)).ToArray();
        var verificationKeys = await keys.GetVerificationKeysAsync(ct);
        var bundle = new OfflineCheckInBundle
        {
            Id = Guid.NewGuid(), StaffUserId = staffUserId, ShowId = showId, GateId = gateId,
            AssignmentId = assignment.Id, AssignmentValidFrom = assignment.ValidFrom,
            AssignmentValidUntil = assignment.ValidUntil,
            IssuedAt = issuedAt,
            ExpiresAt = assignment.ValidUntil is DateTime validUntil
                ? (validUntil < issuedAt.AddHours(ScanLifetimeHours) ? validUntil : issuedAt.AddHours(ScanLifetimeHours))
                : issuedAt.AddHours(ScanLifetimeHours)
        };

        db.OfflineCheckInBundles.Add(bundle);
        db.OfflineCheckInBundleTickets.AddRange(snapshots.Select(ticket => new OfflineCheckInBundleTicket
        {
            BundleId = bundle.Id, TicketId = ticket.TicketId, TokenVersion = ticket.TokenVersion,
            SeatLabel = ticket.SeatLabel, SectionId = ticket.SectionId
        }));
        await db.SaveChangesAsync(ct);

        return new OfflineCheckInBundleResponse(
            bundle.Id, staffUserId, showId, gateId, assignment.ValidFrom, issuedAt, bundle.ExpiresAt,
            qrOptions.Value.Issuer, qrOptions.Value.Audience, verificationKeys,
            snapshots.Select(ticket => new OfflineBundleTicket(
                ticket.TicketId, ticket.TokenVersion, ticket.SeatLabel, ticket.SectionId)).ToList());
    }

    public async Task<IReadOnlyList<OfflineTicketChange>?> GetChangesAsync(
        Guid staffUserId, Guid bundleId, CancellationToken ct)
    {
        var bundle = await db.OfflineCheckInBundles.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == bundleId && x.StaffUserId == staffUserId, ct);
        if (bundle is null || bundle.ExpiresAt <= await ReadDatabaseNowAsync(ct)) return null;
        var snapshots = await db.OfflineCheckInBundleTickets.AsNoTracking()
            .Where(x => x.BundleId == bundleId)
            .Select(x => new OfflineTicketSnapshot(x.TicketId, bundle.ShowId, x.TokenVersion, x.SeatLabel, x.SectionId))
            .ToListAsync(ct);
        return await tickets.GetChangesAsync(snapshots, ct);
    }

    private async Task<DateTime> ReadDatabaseNowAsync(CancellationToken ct)
    {
        if (!db.Database.IsRelational()) return timeProvider.GetUtcNow().UtcDateTime;
        var values = await db.Database.SqlQueryRaw<DateTime>("SELECT CURRENT_TIMESTAMP AS \"Value\"")
            .ToListAsync(ct);
        return values.Count == 0 ? timeProvider.GetUtcNow().UtcDateTime : DateTime.SpecifyKind(values[0], DateTimeKind.Utc);
    }
}

public sealed record OfflineQueuedScan(Guid EventId, string QrToken, DateTimeOffset ScannedAt);
public sealed record OfflineSyncScanResult(
    Guid EventId, string Outcome, DateTime? CheckedInAt = null, string? ErrorCode = null, Guid? GateId = null,
    IReadOnlyList<string>? Warnings = null);
public sealed record OfflineCheckInSyncRequest(Guid BundleId, IReadOnlyList<OfflineQueuedScan> Scans);

/// <summary>Runs each queued scan in its own DI scope/transaction and keeps event IDs idempotent.</summary>
public sealed class OfflineCheckInSyncService(
    IServiceScopeFactory scopeFactory,
    ILogger<OfflineCheckInSyncService> logger)
{
    public async Task<IReadOnlyList<OfflineSyncScanResult>> SyncAsync(
        Guid staffUserId, OfflineCheckInSyncRequest request, string? deviceId, CancellationToken ct)
    {
        if (request.Scans.Count is 0 or > 100)
            throw new ArgumentException("A sync batch must contain between 1 and 100 scans.", nameof(request));

        var results = new List<OfflineSyncScanResult>(request.Scans.Count);
        foreach (var scan in request.Scans)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var processor = scope.ServiceProvider.GetRequiredService<OfflineCheckInEventProcessor>();
                results.Add(await processor.ProcessAsync(staffUserId, request.BundleId, scan, deviceId, ct));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Offline check-in item failed independently (event={EventId}, bundle={BundleId}).",
                    scan.EventId, request.BundleId);
                results.Add(new(scan.EventId, "Rejected", ErrorCode: "ITEM_PROCESSING_ERROR"));
            }
        }
        return results;
    }
}

public sealed class OfflineCheckInEventProcessor(
    AdmissionDbContext db,
    ICrossModuleUnitOfWork uow,
    ITicketStateGuard ticketGuard,
    ITicketQrKeyProvider keys,
    IOptions<AdmissionQrOptions> qrOptions,
    Ticketing.Admission.Observability.CheckInMetrics metrics,
    ILogger<OfflineCheckInEventProcessor> logger)
{
    public async Task<OfflineSyncScanResult> ProcessAsync(
        Guid staffUserId, Guid bundleId, OfflineQueuedScan scan, string? deviceId, CancellationToken ct)
    {
        if (scan.EventId == Guid.Empty || string.IsNullOrWhiteSpace(scan.QrToken) || scan.QrToken.Length > 4096)
            return new(scan.EventId, "Rejected", ErrorCode: "VALIDATION_ERROR");

        var scannedAt = scan.ScannedAt.UtcDateTime;
        var fingerprint = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(scan.QrToken)));
        await using var unit = uow;
        var dbNow = await unit.BeginAsync(ct);
        unit.Enlist(db);

        var bundle = await db.OfflineCheckInBundles.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == bundleId, ct);
        if (bundle is null || bundle.StaffUserId != staffUserId)
        {
            await unit.RollbackAsync(ct);
            return new(scan.EventId, "Rejected", ErrorCode: "OFFLINE_BUNDLE_INVALID");
        }

        await LockEventIdAsync(unit, scan.EventId, ct);
        var replay = await db.OfflineCheckInEvents.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == scan.EventId, ct);
        if (replay is not null)
        {
            await unit.RollbackAsync(ct);
            return replay.BundleId == bundleId && replay.StaffUserId == staffUserId && replay.Fingerprint == fingerprint
                ? ResultFromStored(replay, bundle)
                : new(scan.EventId, "Rejected", ErrorCode: "IDEMPOTENCY_KEY_REUSED");
        }

        if (dbNow > bundle.ExpiresAt.AddDays(7))
        {
            await unit.RollbackAsync(ct);
            return new(scan.EventId, "Rejected", ErrorCode: "OFFLINE_BUNDLE_INVALID");
        }

        var assignment = await db.Assignments.AsNoTracking()
            .Where(x => x.Id == bundle.AssignmentId)
            .Select(x => new { x.ValidFrom, x.ValidUntil, x.RevokedAt })
            .SingleOrDefaultAsync(ct);
        if (assignment is null)
        {
            await unit.RollbackAsync(ct);
            return new(scan.EventId, "Rejected", ErrorCode: "OFFLINE_BUNDLE_INVALID");
        }

        var gateExists = await db.Gates.AsNoTracking()
            .AnyAsync(x => x.Id == bundle.GateId && x.ShowId == bundle.ShowId, ct);
        if (!gateExists)
        {
            await unit.RollbackAsync(ct);
            return new(scan.EventId, "Rejected", ErrorCode: "CHECKIN_FORBIDDEN");
        }

        IReadOnlyList<TicketQrPublicKey> verificationKeys;
        try
        {
            verificationKeys = await keys.GetVerificationKeysAsync(ct);
        }
        catch (Exception ex) when (ex is TicketQrKeyUnavailableException or InvalidOperationException)
        {
            await unit.RollbackAsync(ct);
            logger.LogError(ex, "QR verification keys unavailable while syncing offline Admission scans.");
            return new(scan.EventId, "Rejected", ErrorCode: "QR_KEYS_UNAVAILABLE");
        }

        var verification = TicketQrVerifier.Verify(scan.QrToken, verificationKeys,
            qrOptions.Value.Issuer, qrOptions.Value.Audience, bundle.IssuedAt,
            TimeSpan.FromSeconds(qrOptions.Value.ClockSkewSeconds));
        if (verification.Outcome != TicketQrVerificationOutcome.Valid ||
            !Guid.TryParse(verification.Payload?.TicketId, out var ticketId))
        {
            await unit.RollbackAsync(ct);
            return new(scan.EventId, "Rejected", ErrorCode:
                verification.Outcome == TicketQrVerificationOutcome.Expired ? "EXPIRED_TOKEN" : "INVALID_TOKEN");
        }

        var payload = verification.Payload!;
        if (!Guid.TryParse(payload.ShowId, out var payloadShowId) || payloadShowId != bundle.ShowId)
        {
            await unit.RollbackAsync(ct);
            return new(scan.EventId, "Rejected", ErrorCode: "WRONG_SHOW");
        }

        var allowedTicket = await db.OfflineCheckInBundleTickets.AsNoTracking()
            .SingleOrDefaultAsync(x => x.BundleId == bundleId && x.TicketId == ticketId, ct);
        if (allowedTicket is null || allowedTicket.TokenVersion != payload.TokenVersion)
        {
            await unit.RollbackAsync(ct);
            return new(scan.EventId, "Rejected", ErrorCode: "TICKET_NOT_IN_OFFLINE_SNAPSHOT");
        }

        // Lock with online revocation/check-in. Time claims are checked at the server-recorded
        // bundle issue time; the device clock is forensic data and never chooses a winner.
        var current = await ticketGuard.LockAsync(unit, ticketId, ct);
        if (current is null || current.ShowId != bundle.ShowId)
        {
            await unit.RollbackAsync(ct);
            return new(scan.EventId, "Rejected", ErrorCode: "TICKET_NOT_IN_OFFLINE_SNAPSHOT");
        }

        var revokedAfterBundle = current.State == TicketState.Revoked &&
                                 current.RevokedAt is DateTime revokedAt && revokedAt > bundle.IssuedAt &&
                                 current.TokenVersion == allowedTicket.TokenVersion + 1;
        if (current.State == TicketState.Revoked && !revokedAfterBundle)
        {
            await unit.RollbackAsync(ct);
            return new(scan.EventId, "Rejected", ErrorCode: "TICKET_REVOKED");
        }
        if (current.State == TicketState.Issued && current.TokenVersion != allowedTicket.TokenVersion)
        {
            await unit.RollbackAsync(ct);
            return new(scan.EventId, "Rejected", ErrorCode: "STALE_TOKEN");
        }

        var clockSkewSeconds = (int)Math.Clamp((scannedAt - dbNow).TotalSeconds, int.MinValue, int.MaxValue);
        var assignmentWindowViolation = scannedAt < bundle.AssignmentValidFrom ||
                                        (bundle.AssignmentValidUntil is DateTime bundleUntil && scannedAt >= bundleUntil) ||
                                        scannedAt < assignment.ValidFrom ||
                                        (assignment.ValidUntil is DateTime assignmentUntil && scannedAt >= assignmentUntil) ||
                                        (assignment.RevokedAt is DateTime assignmentRevokedAt && scannedAt >= assignmentRevokedAt);
        var outsideBundleWindow = scannedAt < bundle.IssuedAt || scannedAt > bundle.ExpiresAt;
        var warnings = new List<string>();
        if (Math.Abs((long)clockSkewSeconds) > 300) warnings.Add("DEVICE_CLOCK_SKEW");
        if (assignmentWindowViolation) warnings.Add("SCAN_TIME_OUTSIDE_ASSIGNMENT");
        if (outsideBundleWindow) warnings.Add("SCAN_TIME_OUTSIDE_BUNDLE");
        if (revokedAfterBundle) warnings.Add("ACCEPTED_OFFLINE_AFTER_TICKET_REVOCATION");
        if (Math.Abs((long)clockSkewSeconds) > 300) metrics.RecordOfflineAnomaly("clock_skew");
        if (assignmentWindowViolation) metrics.RecordOfflineAnomaly("assignment_window");
        if (outsideBundleWindow) metrics.RecordOfflineAnomaly("bundle_window");
        if (revokedAfterBundle) metrics.RecordOfflineAnomaly("revoked_after_bundle");

        var checkInEvent = new OfflineCheckInEvent
        {
            Id = scan.EventId, BundleId = bundleId, TicketId = ticketId, StaffUserId = staffUserId,
            ShowId = bundle.ShowId, GateId = bundle.GateId, ScannedAt = scannedAt, SyncedAt = dbNow,
            Fingerprint = fingerprint,
            ClockSkewSeconds = clockSkewSeconds,
            AssignmentWindowViolation = assignmentWindowViolation,
            TicketRevokedAtSync = revokedAfterBundle,
            DeviceId = string.IsNullOrWhiteSpace(deviceId) ? null : deviceId.Trim()[..Math.Min(deviceId.Trim().Length, 128)]
        };

        var checkIn = await db.CheckIns.SingleOrDefaultAsync(x => x.TicketId == ticketId, ct);
        var isWinner = checkIn is null;
        if (checkIn is null)
        {
            checkIn = new CheckIn { Id = Guid.NewGuid(), TicketId = ticketId };
            db.CheckIns.Add(checkIn);
        }
        if (isWinner)
        {
            checkIn.ShowId = bundle.ShowId;
            checkIn.GateId = bundle.GateId;
            checkIn.StaffUserId = staffUserId;
            checkIn.SeatLabel = allowedTicket.SeatLabel;
            checkIn.SectionId = allowedTicket.SectionId;
            checkIn.Outcome = CheckInOutcome.Accepted;
            checkIn.CheckedInAt = dbNow;
            checkIn.CorrelationId = null;
            checkIn.SourceEventId = scan.EventId;
        }

        checkInEvent.Outcome = isWinner ? "Accepted" : "Conflict";
        checkInEvent.CheckedInAt = checkIn.CheckedInAt;
        checkInEvent.ConflictWithEventId = isWinner ? null : checkIn.SourceEventId;
        db.OfflineCheckInEvents.Add(checkInEvent);
        if (revokedAfterBundle)
        {
            db.OfflineRevokedAdmissions.Add(new OfflineRevokedAdmission
            {
                OfflineEventId = scan.EventId,
                TicketId = ticketId,
                ShowId = bundle.ShowId,
                GateId = bundle.GateId,
                StaffUserId = staffUserId,
                ScannedAt = scannedAt,
                SyncedAt = dbNow,
                RevokedAt = current.RevokedAt
            });
        }
        await db.SaveChangesAsync(ct);
        await unit.CommitAsync(ct);

        var outcome = isWinner ? "Accepted" : "Conflict";
        if (!isWinner) metrics.RecordOfflineConflict();
        logger.LogInformation(
            "AUDIT offline check-in {Outcome}: event={EventId} ticket={TicketId} show={ShowId} gate={GateId} staff={StaffId} scannedAt={ScannedAt:O} syncedAt={SyncedAt:O} device={DeviceId}",
            outcome, scan.EventId, ticketId, bundle.ShowId, bundle.GateId, staffUserId, scannedAt, dbNow, checkInEvent.DeviceId);
        if (warnings.Count > 0)
            logger.LogWarning(
                "Offline check-in timing/revocation warning: event={EventId} ticket={TicketId} warnings={Warnings} clockSkewSeconds={ClockSkewSeconds}",
                scan.EventId, ticketId, string.Join(',', warnings), clockSkewSeconds);
        if (!isWinner) warnings.Add("TICKET_ALREADY_ACCEPTED_BY_EARLIER_SERVER_SYNC");
        return new(scan.EventId, outcome, checkIn.CheckedInAt,
            isWinner ? null : "TICKET_ALREADY_USED", bundle.GateId, warnings);
    }

    private static OfflineSyncScanResult ResultFromStored(OfflineCheckInEvent row, OfflineCheckInBundle bundle)
    {
        var warnings = new List<string>();
        if (Math.Abs((long)row.ClockSkewSeconds) > 300) warnings.Add("DEVICE_CLOCK_SKEW");
        if (row.AssignmentWindowViolation) warnings.Add("SCAN_TIME_OUTSIDE_ASSIGNMENT");
        if (row.ScannedAt < bundle.IssuedAt || row.ScannedAt > bundle.ExpiresAt)
            warnings.Add("SCAN_TIME_OUTSIDE_BUNDLE");
        if (row.TicketRevokedAtSync) warnings.Add("ACCEPTED_OFFLINE_AFTER_TICKET_REVOCATION");
        if (row.Outcome == "Conflict") warnings.Add("TICKET_ALREADY_ACCEPTED_BY_EARLIER_SERVER_SYNC");
        return new(row.Id, row.Outcome, row.CheckedInAt, row.Outcome == "Conflict" ? "TICKET_ALREADY_USED" : null,
            bundle.GateId, warnings);
    }

    private static async Task LockEventIdAsync(ICrossModuleUnitOfWork unit, Guid eventId, CancellationToken ct)
    {
        if (unit.Connection is not Npgsql.NpgsqlConnection connection ||
            unit.Transaction is not Npgsql.NpgsqlTransaction transaction) return;
        await using var command = new Npgsql.NpgsqlCommand(
            "SELECT pg_advisory_xact_lock(hashtextextended(@event_id::text, 0));", connection, transaction);
        command.Parameters.Add(new Npgsql.NpgsqlParameter("event_id", NpgsqlTypes.NpgsqlDbType.Uuid) { Value = eventId });
        await command.ExecuteNonQueryAsync(ct);
    }
}
