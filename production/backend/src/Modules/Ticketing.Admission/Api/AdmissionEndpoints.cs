using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Ticketing.Admission.Application;
using Ticketing.Core.Abstractions;

namespace Ticketing.Admission.Api;

/// <summary>
/// API check-in (ADMISSION-002) và API nội bộ cấp/thu hồi assignment (D8).
///
/// <para><b>Route/body đúng D1 đã chốt 2026-09-30:</b> <c>POST /api/admission/check-ins</c>
/// với body <c>{ showId, qrToken, gateId }</c> và header <c>Idempotency-Key</c> bắt buộc.
/// Route đúng hệt docs (D12), không tạo biến thể thứ hai.</para>
///
/// <para><b>Không có nhánh nào nhận staffId/showId từ client để tin.</b> Staff resolve từ
/// session; show/gate từ body chỉ dùng để tra assignment, và vé phải khớp show đó mới được
/// nhận — nếu không, response là <c>WRONG_SHOW</c>.</para>
/// </summary>
public static class AdmissionEndpoints
{
    private const string IdempotencyHeader = "Idempotency-Key";

    public static IEndpointRouteBuilder MapAdmissionEndpoints(this IEndpointRouteBuilder app)
    {
        // ------------------------------------------------------------------
        // Quét vé
        // ------------------------------------------------------------------
        app.MapPost("/api/admission/check-ins", CheckInAsync)
            .RequireAuthorization()
            .WithTags("Admission");

        // ------------------------------------------------------------------
        // Provisioning assignment — Operations (permission admission.assignment.manage).
        // Chưa có FE quản trị trong Phase 9 (D8/D14). Route ghi tường minh thay vì MapGroup(""),
        // vì group + segment rỗng sinh ra dấu "/" ở cuối: trông như route khác hẳn và dễ sai
        // khi đối chiếu với docs.
        // ------------------------------------------------------------------
        app.MapPost(AssignmentsRoute, GrantAssignmentAsync)
            .RequireAuthorization(ProvisioningPolicy)
            .WithTags("Admission");

        app.MapPost(AssignmentsRoute + "/{assignmentId:guid}/revoke", RevokeAssignmentAsync)
            .RequireAuthorization(ProvisioningPolicy)
            .WithTags("Admission");

        return app;
    }

    private const string AssignmentsRoute = "/api/admission/internal/assignments";

    /// <summary>Policy cho thao tác nâng quyền staff: bắt buộc MFA, quyền kiểm tra ở handler.</summary>
    private const string ProvisioningPolicy = "PrivilegedMfa";

    private static async Task<IResult> CheckInAsync(
        CheckInRequest request,
        HttpContext http,
        CheckInService service,
        ICurrentUserContext user,
        CancellationToken ct)
    {
        // 401 CHỈ dành cho staff auth (D1) — thiếu session thì không nói gì thêm về vé.
        if (user.UserId is not Guid staffId)
        {
            return Results.Json(
                new { error = "ValidationError", errorCode = "UNAUTHENTICATED" },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var idempotencyKey = http.Request.Headers.TryGetValue(IdempotencyHeader, out var raw)
            ? raw.FirstOrDefault()
            : null;

        var result = await service.ExecuteAsync(
            request, idempotencyKey, staffId, http.TraceIdentifier, ct);

        // Retry khi request trùng key đang được xử lý: nói rõ chờ bao lâu thay vì bắt client đoán.
        if (result.Code == CheckInResultCode.IdempotencyInProgress)
            http.Response.Headers.RetryAfter = "2";

        return Results.Json(result.Body, statusCode: result.Status);
    }

    // ------------------------------------------------------------------
    // Assignment provisioning
    // ------------------------------------------------------------------

    private static async Task<IResult> GrantAssignmentAsync(
        AssignmentGrantRequest request,
        HttpContext http,
        CheckInAssignmentStore assignments,
        ICurrentUserContext user,
        CancellationToken ct)
    {
        if (DenyProvisioningAsync(user, http) is { } denied) return denied;
        if (user!.UserId is not Guid grantedBy) return Results.Unauthorized();

        if (request.StaffUserId == Guid.Empty || request.ShowId == Guid.Empty || request.GateId == Guid.Empty ||
            request.OrganizationId == Guid.Empty)
        {
            return BadRequestRequest("staffUserId, showId, gateId and organizationId are required.");
        }

        // Thời điểm hiệu lực/DB clock: dùng clock của server, không tin client.
        var now = DateTime.UtcNow;
        var assignment = await assignments.GrantAsync(
            request with
            {
                GrantedBy = grantedBy,
                Permission = AdmissionPermissions.CheckInExecute,
                ValidFrom = request.ValidFrom == default ? now : request.ValidFrom
            },
            now, ct);

        return Results.Ok(new
        {
            assignment.Id,
            assignment.StaffUserId,
            assignment.ShowId,
            assignment.GateId,
            assignment.OrganizationId,
            assignment.Permission,
            assignment.ValidFrom,
            assignment.ValidUntil,
            assignment.RevokedAt,
            assignment.GrantedBy
        });
    }

    private static async Task<IResult> RevokeAssignmentAsync(
        Guid assignmentId,
        HttpContext http,
        CheckInAssignmentStore assignments,
        ICurrentUserContext user,
        CancellationToken ct)
    {
        if (DenyProvisioningAsync(user, http) is { } denied) return denied;
        if (user!.UserId is not Guid actor) return Results.Unauthorized();

        var assignment = await assignments.RevokeAsync(assignmentId, DateTime.UtcNow, ct);
        // Không phân biệt "không tồn tại" với "không được phép" — tránh dò ra phân công ngoài scope.
        if (assignment is null)
        {
            return Results.Json(
                new { error = "NotFound", errorCode = "ASSIGNMENT_NOT_FOUND" },
                statusCode: StatusCodes.Status404NotFound);
        }

        return Results.Ok(new
        {
            assignment.Id,
            assignment.StaffUserId,
            assignment.ShowId,
            assignment.GateId,
            assignment.Permission,
            assignment.RevokedAt,
            revokedBy = actor
        });
    }

    /// <summary>
    /// Chỉ Operations được cấp/thu hồi assignment. Kiểm tra server-side theo permission
    /// org-scoped <c>admission.assignment.manage</c>; thiếu quyền trả 403 KHÔNG nói thêm gì về
    /// show/gate nào tồn tại.
    /// </summary>
    private static IResult? DenyProvisioningAsync(ICurrentUserContext user, HttpContext http)
    {
        _ = http;
        if (user.UserId is null || !user.HasPermission(AdmissionPermissions.AssignmentManage))
        {
            return Results.Json(
                new { error = "Forbidden", errorCode = "ASSIGNMENT_FORBIDDEN" },
                statusCode: StatusCodes.Status403Forbidden);
        }

        return null;
    }

    private static IResult BadRequestRequest(string detail) =>
        Results.Json(
            new { error = "ValidationError", errorCode = "VALIDATION_ERROR", detail },
            statusCode: StatusCodes.Status400BadRequest);
}
