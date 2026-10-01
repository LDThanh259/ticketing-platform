using Microsoft.AspNetCore.Http;
using Ticketing.Core.Resources;
using Ticketing.Infrastructure.Middleware;
using Ticketing.Ticketing.Application;

namespace Ticketing.Ticketing.Api;

/// <summary>
/// Adapter lỗi của module Ticketing sang Problem Details: luôn có <c>code</c> (số nguyên theo
/// quy ước chung) và <c>errorCode</c> (tên SCREAMING_SNAKE ổn định) để client không đoán mò.
///
/// <para>Body KHÔNG bao giờ chứa token QR, chữ ký hay PII.</para>
/// </summary>
public static class TicketingProblem
{
    public static IResult Result(
        HttpContext http,
        QrIssueOutcome outcome,
        string? detail = null) => outcome switch
    {
        // Vé không tồn tại và vé của người khác dùng CHUNG một đáp án: không lộ sự tồn tại.
        QrIssueOutcome.NotFound => Problem(
            http, StatusCodes.Status404NotFound, BusinessErrorCodes.NotFound, "NOT_FOUND",
            detail ?? "Resource not found."),
        QrIssueOutcome.Revoked => Problem(
            http, StatusCodes.Status409Conflict, BusinessErrorCodes.TicketRevoked, "TICKET_REVOKED",
            detail ?? "This ticket has been revoked."),
        QrIssueOutcome.ShowUnavailable => Problem(
            http, StatusCodes.Status409Conflict, BusinessErrorCodes.ShowNotFound, "TICKET_SHOW_UNAVAILABLE",
            detail ?? "The show for this ticket is no longer available."),
        QrIssueOutcome.ShowCancelled => Problem(
            http, StatusCodes.Status409Conflict, BusinessErrorCodes.EventCancelled, "SHOW_CANCELLED",
            detail ?? "The show for this ticket was cancelled."),
        QrIssueOutcome.NotConfigured => Problem(
            http, StatusCodes.Status503ServiceUnavailable, BusinessErrorCodes.QrSigningNotConfigured, "QR_NOT_CONFIGURED",
            detail ?? "Ticket QR signing is not configured."),
        _ => Problem(
            http, StatusCodes.Status500InternalServerError, BusinessErrorCodes.InternalError, "INTERNAL_ERROR",
            "Unexpected error.")
    };

    private static IResult Problem(
        HttpContext http, int status, int numericCode, string errorCode, string detail) =>
        ApiProblem.Problem(
            http, status, numericCode, detail,
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["errorCode"] = errorCode });
}