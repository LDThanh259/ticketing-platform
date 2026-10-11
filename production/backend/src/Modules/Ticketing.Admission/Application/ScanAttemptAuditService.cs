using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Ticketing.Admission.Domain;
using Ticketing.Admission.Observability;
using Ticketing.Admission.Persistence;

namespace Ticketing.Admission.Application;

public sealed class ScanAttemptAuditService(
    AdmissionDbContext db,
    CheckInMetrics metrics,
    TimeProvider timeProvider,
    ILogger<ScanAttemptAuditService> logger)
{
    public async Task RecordAsync(
        CheckInRequest request,
        CheckInOutcomeResult result,
        Guid staffUserId,
        string? deviceId,
        string? clientIp,
        string? correlationId,
        CancellationToken ct)
    {
        try
        {
            var now = timeProvider.GetUtcNow().UtcDateTime;
            var ticketId = result.VerifiedTicketId ?? GetReplayTicketId(result);
            var attempt = new ScanAttempt
            {
                Id = Guid.NewGuid(),
                ShowId = request.ShowId,
                GateId = request.GateId,
                StaffUserId = staffUserId,
                TicketId = ticketId,
                Outcome = result.Code.ToString(),
                TokenFingerprint = Fingerprint(request.QrToken),
                DeviceId = Limit(deviceId, 128),
                ClientIp = Limit(clientIp, 64),
                CorrelationId = Limit(correlationId, 64),
                AttemptedAt = now
            };
            db.ScanAttempts.Add(attempt);
            await db.SaveChangesAsync(ct);

            if (result.Code == CheckInResultCode.AlreadyUsed && ticketId is Guid verifiedTicketId)
            {
                var earlierGate = await db.ScanAttempts.AsNoTracking().AnyAsync(x =>
                    x.Id != attempt.Id && x.TicketId == verifiedTicketId && x.GateId != request.GateId &&
                    x.AttemptedAt >= now.AddMinutes(-5) && x.AttemptedAt < now &&
                    (x.Outcome == nameof(CheckInResultCode.Accepted) ||
                     x.Outcome == nameof(CheckInResultCode.AlreadyUsed)), ct);
                if (earlierGate)
                {
                    metrics.RecordCrossGateTicketScan();
                    logger.LogWarning(
                        "Ticket scanned at multiple gates within five minutes (ticket={TicketId} gate={GateId} staff={StaffId} corr={CorrelationId}).",
                        verifiedTicketId, request.GateId, staffUserId, correlationId);
                }
            }
        }
        catch (Exception ex)
        {
            // Diagnostics must not turn a committed admission decision into a failed response.
            logger.LogError(ex, "Could not persist check-in scan attempt (show={ShowId} gate={GateId} corr={CorrelationId}).",
                request.ShowId, request.GateId, correlationId);
        }
    }

    private static Guid? GetReplayTicketId(CheckInOutcomeResult result)
    {
        if (result.Code != CheckInResultCode.Replayed || result.Body is not JsonElement body ||
            !body.TryGetProperty("ticketId", out var ticketId) || ticketId.ValueKind != JsonValueKind.String)
            return null;
        return Guid.TryParse(ticketId.GetString(), out var parsed) ? parsed : null;
    }

    private static string Fingerprint(string? token) => Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes(token ?? ""))).ToLowerInvariant();

    private static string? Limit(string? value, int length) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim()[..Math.Min(value.Trim().Length, length)];
}
