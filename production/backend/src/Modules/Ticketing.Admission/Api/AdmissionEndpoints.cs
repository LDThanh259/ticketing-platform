using Ticketing.Core.Contracts.EventAccess;
using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Ticketing.Admission.Application;
using Ticketing.Admission.Domain;
using Ticketing.Admission.Observability;
using Ticketing.Admission.Persistence;
using Ticketing.Core.Abstractions;
using Ticketing.Core.Contracts;
using Ticketing.Infrastructure.Auth;
using Ticketing.Infrastructure.Auditing;

namespace Ticketing.Admission.Api;

/// <summary>
/// API check-in (ADMISSION-002), API nội bộ cấp/thu hồi assignment và API nội bộ quản lý cổng
/// (D8).
///
/// <para><b>Route/body đúng D1 đã chốt 2026-09-30:</b> <c>POST /api/admission/check-ins</c>
/// với body <c>{ showId, qrToken, gateId }</c> và header <c>Idempotency-Key</c> bắt buộc.
/// Route đúng hệt docs (D12), không tạo biến thể thứ hai.</para>
///
/// <para><b>Không có nhánh nào nhận staffId/showId từ client để tin.</b> Staff resolve từ
/// session; show/gate từ body chỉ dùng để tra assignment và tra bảng <c>gates</c>, và vé phải
/// khớp show đó mới được nhận — nếu không, response là <c>WRONG_SHOW</c>.</para>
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
            // Staff đã đăng nhập chia theo tài khoản; chỉ request ẩn danh chia ngân sách IP.
            .RequireRateLimiting(AdmissionRateLimitPolicies.CheckIn)
            .WithTags("Admission");

        app.MapGet("/api/admission/my-check-in-scopes", ListMyCheckInScopesAsync)
            .RequireAuthorization()
            .WithTags("Admission");

        app.MapPost("/api/admission/offline-check-in-bundles", CreateOfflineBundleAsync)
            .RequireAuthorization()
            .WithTags("Admission");

        app.MapGet("/api/admission/offline-check-in-bundles/{bundleId:guid}/ticket-changes", GetOfflineTicketChangesAsync)
            .RequireAuthorization()
            .WithTags("Admission");

        app.MapPost("/api/admission/offline-check-ins/sync", SyncOfflineCheckInsAsync)
            .RequireAuthorization()
            .RequireRateLimiting(AdmissionRateLimitPolicies.OfflineSync)
            .WithTags("Admission");

        app.MapPost("/api/admission/offline-check-ins/status", GetOfflineCheckInStatusesAsync)
            .RequireAuthorization()
            .RequireRateLimiting(AdmissionRateLimitPolicies.OfflineStatus)
            .WithTags("Admission");

        // ------------------------------------------------------------------
        // Organizer provisioning — permission admission.assignment.manage.
        // Route ghi tường minh thay vì MapGroup(""), vì group + segment rỗng sinh dấu "/" cuối.
        // ------------------------------------------------------------------
        app.MapPost(AssignmentsRoute, GrantAssignmentAsync)
            .RequireAuthorization(ProvisioningPolicy)
            .WithTags("Admission");

        app.MapGet(AssignmentsRoute, ListAssignmentsAsync)
            .RequireAuthorization(ProvisioningPolicy)
            .WithTags("Admission");

        app.MapPost(AssignmentsRoute + "/{assignmentId:guid}/revoke", RevokeAssignmentAsync)
            .RequireAuthorization(ProvisioningPolicy)
            .WithTags("Admission");

        // ------------------------------------------------------------------
        // Quản lý cổng — cùng provisioning owner của assignment (D8): cùng policy MFA,
        // cùng permission org-scoped, cùng audit. Không có endpoint XOÁ: cổng đã có lịch
        // sử check-in là dữ liệu đối soát, nên cách ngừng dùng là kích hoạt/vô hiệu hoá.
        // ------------------------------------------------------------------
        app.MapPost(ShowGatesRoute, CreateGateAsync)
            .RequireAuthorization(ProvisioningPolicy)
            .WithTags("Admission");

        app.MapGet("/api/admission/internal/organizations/members", ListOrganizationStaffAsync)
            .RequireAuthorization(ProvisioningPolicy)
            .WithTags("Admission");

        app.MapGet(ShowGatesRoute, ListGatesAsync)
            .RequireAuthorization(ProvisioningPolicy)
            .WithTags("Admission");

        app.MapPost(GatesRoute + "/{gateId:guid}/deactivate", DeactivateGateAsync)
            .RequireAuthorization(ProvisioningPolicy)
            .WithTags("Admission");

        app.MapPost(GatesRoute + "/{gateId:guid}/activate", ActivateGateAsync)
            .RequireAuthorization(ProvisioningPolicy)
            .WithTags("Admission");

        return app;
    }

    private const string AssignmentsRoute = "/api/admission/internal/assignments";

    private const string ShowGatesRoute = "/api/admission/internal/shows/{showId:guid}/gates";

    private const string GatesRoute = "/api/admission/internal/gates";

    /// <summary>Policy cho thao tác nâng quyền staff: bắt buộc MFA, quyền kiểm tra ở handler.</summary>
    private const string ProvisioningPolicy = "PrivilegedMfa";

    private static async Task<IResult> CheckInAsync(
        CheckInRequest request,
        HttpContext http,
        CheckInService service,
        ICurrentUserContext user,
        CheckInMetrics metrics,
        ScanAttemptAuditService attempts,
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

        var started = Stopwatch.GetTimestamp();
        var result = await service.ExecuteAsync(
            request, idempotencyKey, staffId, http.TraceIdentifier, ct);

        await attempts.RecordAsync(
            request, result, staffId,
            http.Request.Headers["X-Scanner-Device-Id"].FirstOrDefault(),
            http.Connection.RemoteIpAddress?.ToString(),
            http.TraceIdentifier, ct);

        // Metric kết quả nghiệp vụ; metric HTTP toàn request được ghi ở middleware ngoài limiter.
        metrics.RecordScan(result.Code);
        metrics.RecordDuration(result.Code, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        if (result.Code is not (CheckInResultCode.ValidationError or CheckInResultCode.Unauthenticated or CheckInResultCode.Forbidden))
            metrics.RecordScanByGate(result.Code, request.GateId);

        // Retry khi request trùng key đang được xử lý: nói rõ chờ bao lâu thay vì bắt client đoán.
        if (result.Code == CheckInResultCode.IdempotencyInProgress)
            http.Response.Headers.RetryAfter = "2";

        return Results.Json(result.Body, statusCode: result.Status);
    }

    private static async Task<IResult> ListMyCheckInScopesAsync(
        ICurrentUserContext user,
        CheckInAssignmentStore assignments,
        StaffCheckInEligibility staff,
        CancellationToken ct)
    {
        if (user.UserId is not Guid staffId)
        {
            return Results.Json(
                new { error = "ValidationError", errorCode = "UNAUTHENTICATED" },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var now = DateTime.UtcNow;
        var scopes = await assignments.ListActiveCheckInScopesAsync(staffId, now, ct);
        var items = new List<ActiveCheckInScope>(scopes.Count);
        foreach (var scope in scopes)
            if (await staff.IsEligibleAsync(staffId, scope.OrganizationId, scope.ShowId, now, scope.EventMemberId, ct))
                items.Add(scope);
        return Results.Ok(new { items });
    }

    private static async Task<IResult> CreateOfflineBundleAsync(
        OfflineCheckInBundleRequest request,
        ICurrentUserContext user,
        OfflineCheckInBundleService bundles,
        CancellationToken ct)
    {
        if (user.UserId is not Guid staffId)
            return Results.Json(new { errorCode = "UNAUTHENTICATED" }, statusCode: StatusCodes.Status401Unauthorized);
        if (request.ShowId == Guid.Empty || request.GateId == Guid.Empty)
            return Results.Json(new { errorCode = "VALIDATION_ERROR" }, statusCode: StatusCodes.Status400BadRequest);

        try
        {
            var bundle = await bundles.CreateAsync(staffId, request.ShowId, request.GateId, ct);
            return bundle is null
                ? Results.Json(new { errorCode = "CHECKIN_FORBIDDEN" }, statusCode: StatusCodes.Status403Forbidden)
                : Results.Ok(bundle);
        }
        catch (TicketQrKeyUnavailableException)
        {
            return Results.Json(new { errorCode = "QR_KEYS_UNAVAILABLE" }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static async Task<IResult> SyncOfflineCheckInsAsync(
        OfflineCheckInSyncRequest request,
        HttpContext http,
        ICurrentUserContext user,
        OfflineCheckInSyncService sync,
        CheckInMetrics metrics,
        CancellationToken ct)
    {
        if (user.UserId is not Guid staffId)
            return Results.Json(new { errorCode = "UNAUTHENTICATED" }, statusCode: StatusCodes.Status401Unauthorized);
        if (request.BundleId == Guid.Empty || request.Scans is null || request.Scans.Count is 0 or > 100)
            return Results.Json(new { errorCode = "VALIDATION_ERROR", detail = "scans must contain 1..100 items." },
                statusCode: StatusCodes.Status400BadRequest);

        var results = await sync.SyncAsync(staffId, request,
            http.Request.Headers["X-Scanner-Device-Id"].FirstOrDefault(), ct);
        foreach (var result in results)
        {
            var code = result.Outcome switch
            {
                "Accepted" => CheckInResultCode.Accepted,
                "AlreadyUsed" => CheckInResultCode.AlreadyUsed,
                _ => (CheckInResultCode?)null
            };
            if (code is { } value)
            {
                metrics.RecordScan(value);
                if (result.GateId is Guid gateId) metrics.RecordScanByGate(value, gateId);
            }
        }
        return Results.Ok(new { items = results });
    }

    private static async Task<IResult> GetOfflineTicketChangesAsync(
        Guid bundleId,
        ICurrentUserContext user,
        OfflineCheckInBundleService bundles,
        CancellationToken ct)
    {
        if (user.UserId is not Guid staffId)
            return Results.Json(new { errorCode = "UNAUTHENTICATED" }, statusCode: StatusCodes.Status401Unauthorized);
        var changes = await bundles.GetChangesAsync(staffId, bundleId, ct);
        return changes is null
            ? Results.NotFound(new { errorCode = "OFFLINE_BUNDLE_NOT_FOUND" })
            : Results.Ok(new { changes });
    }

    private static async Task<IResult> GetOfflineCheckInStatusesAsync(
        OfflineCheckInStatusRequest request,
        ICurrentUserContext user,
        AdmissionDbContext db,
        TimeProvider timeProvider,
        CancellationToken ct)
    {
        if (user.UserId is not Guid staffId)
            return Results.Json(new { errorCode = "UNAUTHENTICATED" }, statusCode: StatusCodes.Status401Unauthorized);
        if (request.EventIds is null || request.EventIds.Count is 0 or > 100 ||
            request.EventIds.Any(id => id == Guid.Empty))
            return Results.Json(new { errorCode = "VALIDATION_ERROR", detail = "eventIds must contain 1..100 IDs." },
                statusCode: StatusCodes.Status400BadRequest);

        var items = await db.OfflineCheckInEvents.AsNoTracking()
            .Where(x => x.StaffUserId == staffId && request.EventIds.Contains(x.Id) &&
                        (x.Outcome == "Accepted" || x.Outcome == "Conflict"))
            .Select(x => new OfflineCheckInEventStatus(x.Id, x.TicketId, x.Outcome, x.CheckedInAt,
                x.ConflictWithEventId))
            .ToListAsync(ct);
        return Results.Ok(new { items, serverNow = timeProvider.GetUtcNow() });
    }

    // ------------------------------------------------------------------
    // Assignment provisioning
    // ------------------------------------------------------------------

    private static async Task<IResult> GrantAssignmentAsync(
        AssignmentGrantRequest request,
        HttpContext http,
        CheckInAssignmentStore assignments,
        IOrganizationStaffDirectory staffDirectory,
        GateStore gates,
        AdmissionDbContext db,
        ICurrentUserContext user,
        IOrgPermissionEvaluator permissions,
        IShowOrganizationResolver showOrganizations,
        ICatalogShowScheduleReader showSchedule,
        IAuditLogWriter audit,
        CancellationToken ct)
    {
        var allowed = await DenyProvisioningAsync(user, http, permissions, ct, request.ShowId);
        if (allowed is not var (grantedBy, org)) return Forbidden();

        if (request.StaffUserId == Guid.Empty || request.ShowId == Guid.Empty || request.GateId == Guid.Empty)
        {
            return BadRequestRequest("staffUserId, showId and gateId are required.");
        }

        if (!await staffDirectory.IsActiveAsync(org, request.StaffUserId, ct))
        {
            return Results.Json(
                new { error = "ValidationError", errorCode = "STAFF_NOT_ACTIVE_ORG_MEMBER" },
                statusCode: StatusCodes.Status422UnprocessableEntity);
        }

        // organizationId trong body KHÔNG quyết định gì: tổ chức là header. Nếu client gửi
        // kèm mà khác header thì trả 400 thay vì âm thầm bỏ qua — bỏ qua tạo cái bẫy "caller
        // nghĩ mình đang cấp cho tổ chức B" trong khi hệ thống ghi cho tổ chức A.
        if (request.OrganizationId != Guid.Empty && request.OrganizationId != org)
        {
            return BadRequestRequest(
                "organizationId must match the X-Organization-Id header, or be omitted.");
        }

        // Header nói rõ NGƯỜI GỌI thuộc tổ chức nào; chưa nói gì về SHOW. Không kiểm bước này
        // thì quản lý ở tổ chức A cứ biết showId của tổ chức B là cấp được phân công trỏ
        // tới show đó, và nhân viên A quét được vé của show B.
        if (await AuthorizeShowAsync(request.ShowId, showOrganizations, org, ct) is { } denied) return denied;

        // Cổng phải tồn tại, đang hoạt động và THUỘC ĐÚNG show này. Không kiểm thì một
        // gateId bất kỳ (kể cả của show khác, của tổ chức khác) là phân công hợp lệ, và
        // lịch sử check-in sau đó không truy vết được về tổ chức nào.
        // Thứ tự: show thuộc tổ chức đã xác nhận trước, nên "cổng không khớp" chỉ nói được
        // về show mà người gọi đang được phép quản lý — không lộ ra dữ liệu tổ chức khác.
        var gateLookup = await gates.ResolveAsync(request.ShowId, request.GateId, ct);
        if (gateLookup != GateLookup.Usable) return GateDenied(gateLookup);

        var schedule = await showSchedule.GetScheduleAsync(request.ShowId, ct);
        if (schedule is null) return Results.NotFound(new { errorCode = "SHOW_NOT_FOUND" });
        if (schedule.IsCancelled) return Results.Conflict(new { errorCode = "SHOW_CANCELLED" });

        var now = await ReadDatabaseNowAsync(db, ct);
        var earliest = AsUtc(schedule.StartAt).AddHours(-4);
        var latest = AsUtc(schedule.EndAt).AddHours(24);
        var validFrom = request.ValidFrom == default
            ? (now > earliest ? now : earliest)
            : AsUtc(request.ValidFrom);
        var validUntil = request.ValidUntil is null ? latest : AsUtc(request.ValidUntil.Value);
        if (validUntil <= validFrom)
            return BadRequestRequest("validUntil must be later than validFrom.");

        var (scanner, notScanner) = await RequireEventScannerAsync(http, request.StaffUserId, request.ShowId, org, now, ct);
        if (notScanner is not null) return notScanner;
        // Ca không sống lâu hơn lần tham gia sự kiện làm căn cứ.
        if (scanner?.ValidUntil is DateTime memberUntil && AsUtc(memberUntil) < validUntil)
        {
            validUntil = AsUtc(memberUntil);
            if (validUntil <= validFrom) return NotEventScanner();
        }
        var outsideScheduleWindow = validFrom < earliest || validUntil > latest;
        var overrideGranted = false;
        if (outsideScheduleWindow)
        {
            overrideGranted = user.UserId is Guid actor &&
                await permissions.HasPermissionAsync(actor, AdmissionPermissions.AssignmentScheduleOverride, org, ct);
            if (!overrideGranted)
                return Results.Json(new
                {
                    errorCode = "ASSIGNMENT_WINDOW_OVERRIDE_REQUIRED",
                    allowedFrom = earliest,
                    allowedUntil = latest
                }, statusCode: StatusCodes.Status403Forbidden);
            if (string.IsNullOrWhiteSpace(request.OverrideReason) ||
                request.OverrideReason.Trim().Length is < 10 or > 512)
                return BadRequestRequest("overrideReason must be 10 to 512 characters and explain the extended window.");
        }

        // Transaction MỞ TRƯỚC khi ghi phân công: store gọi SaveChangesAsync bên trong, có
        // transaction đang mở thì lần save đó chỉ commit khi tx.CommitAsync ở dưới.
        // Trước đây transaction mở sau store ⇒ audit hỏng thì phân công đã nằm trong DB,
        // còn audit thì không có: đúng trạng thái "quyền quét vé không có vết" mà D8 cấm.
        var transaction = await BeginAtomicAsync(db, ct);
        try
        {
            // ĐỌC LẠI DƯỚI KHOÁ, trong chính transaction ghi phân công. Lần tra ở trên là để
            // trả đúng mã lỗi chi tiết (404/422/409); lần này mới là thứ BẢO VỆ bất biến
            // "không tạo phân công cho cổng đã đóng". Nếu chỉ đọc không khoá thì lệnh vô hiệu
            // hoá cổng có thể commit giữa lúc rồi phân công vẫn được ghi vào.
            //
            // Chỉ làm với provider quan hệ: GetDbConnection() ném với provider in-memory,
            // và đường đó không có transaction để khoá vào. Bỏ qua hẳn, không truyền
            // transaction null xuống GateRowLock — khoá chỉ tồn tại được nhờ transaction.
            if (transaction is not null && db.Database.IsRelational())
            {
                var locked = await GateRowLock.LockAsync(
                    (NpgsqlConnection)db.Database.GetDbConnection(),
                    (NpgsqlTransaction)transaction.GetDbTransaction(),
                    request.ShowId, request.GateId, http.RequestAborted);

                if (locked is null || !string.Equals(locked.Status, GateStatus.Active.ToString(), StringComparison.Ordinal))
                {
                    await RollbackAsync(db, transaction, http);
                    return GateDenied(await gates.ResolveAsync(request.ShowId, request.GateId, http.RequestAborted));
                }
            }

            // Đồng bộ với tin thu hồi quyền soát vé: lấy khóa của bản ghi nhân sự rồi kiểm lại điều
            // kiện. Thu hồi đã commit trước đó thì lần kiểm này thấy; thu hồi đến sau thì consumer
            // chờ khóa tới khi ca này commit rồi mới đóng nó. Nhờ vậy không có ca mới thiếu RevokedAt
            // (Q11: tắt flag vẫn không mở lại quyền đã thu hồi).
            if (scanner?.EventMemberId is Guid lockedMember)
            {
                await assignments.LockEventMemberAsync(lockedMember, ct);
                // Giờ thật sau khi có khóa (clock_timestamp, không phải giờ bắt đầu transaction): thu
                // hồi commit trong lúc chờ khóa phải bị thấy. Hạn mới của bản ghi cũng kẹp lại ca.
                var lockedAt = await ReadClockNowAsync(db, ct);
                var (recheck, _) = await RequireEventScannerAsync(http, request.StaffUserId, request.ShowId, org, lockedAt, ct);
                if (recheck?.EventMemberId != lockedMember)
                {
                    await RollbackAsync(db, transaction, http);
                    return NotEventScanner();
                }
                if (recheck.ValidUntil is DateTime recheckUntil && AsUtc(recheckUntil) < validUntil)
                    validUntil = AsUtc(recheckUntil);
                if (validUntil <= validFrom || validUntil <= lockedAt)
                {
                    await RollbackAsync(db, transaction, http);
                    return NotEventScanner();
                }
            }

            var assignment = await assignments.GrantAsync(
                request with
                {
                    OrganizationId = org,
                    GrantedBy = grantedBy,
                    Permission = AdmissionPermissions.CheckInExecute,
                    ValidFrom = validFrom,
                    ValidUntil = validUntil,
                    EventMemberId = scanner?.EventMemberId,
                    ValidFromDefaulted = request.ValidFrom == default
                },
                now, ct);

            if (assignment is null)
            {
                // Đã có phân công còn hiệu lực cho đúng (staff, show, gate) nhưng thuộc tổ
                // chức khác. Trả 403 chứ không phải tạo dòng mới: hai dòng cho cùng một
                // (staff, show, gate) sẽ làm IsAssignedAsync — vốn không lọc tổ chức — mở
                // quyền quét cho nhân viên của cả hai tổ chức.
                await RollbackAsync(db, transaction, http);
                return Results.Json(
                    new { error = "Forbidden", errorCode = "ASSIGNMENT_OWNED_BY_ANOTHER_ORGANIZATION" },
                    statusCode: StatusCodes.Status403Forbidden);
            }

            // Cấp quyền quét vé là thao tác nâng quyền: bắt buộc có vết ai/lúc/nào/phạm vi. Ghi
            // metadata chỉ gồm id và scope — không có PII, không có token.
            await WriteAuditAndCommitAsync(db, transaction, audit, "admission.assignment.granted", "admission_assignment", grantedBy, assignment.Id, new
            {
                staffUserId = assignment.StaffUserId,
                showId = assignment.ShowId,
                gateId = assignment.GateId,
                organizationId = assignment.OrganizationId,
                permission = assignment.Permission,
                validFrom = assignment.ValidFrom,
                validUntil = assignment.ValidUntil,
                scheduleOverride = overrideGranted,
                overrideReason = overrideGranted ? request.OverrideReason!.Trim() : null
            }, http, ct);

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
        catch
        {
            await RollbackAsync(db, transaction, http);
            throw;
        }
    }

    private static async Task<IResult> RevokeAssignmentAsync(
        Guid assignmentId,
        HttpContext http,
        CheckInAssignmentStore assignments,
        AdmissionDbContext db,
        ICurrentUserContext user,
        IOrgPermissionEvaluator permissions,
        IAuditLogWriter audit,
        CancellationToken ct)
    {
        var revokeShowId = await db.Assignments.AsNoTracking()
            .Where(a => a.Id == assignmentId).Select(a => (Guid?)a.ShowId).SingleOrDefaultAsync(ct);
        var allowed = await DenyProvisioningAsync(user, http, permissions, ct, revokeShowId);
        if (allowed is not var (actor, org)) return Forbidden();

        // Lọc theo tổ chức ngay trong truy vấn: phân công thuộc tổ chức khác phải trả 404 y hệt
        // "không tồn tại", vừa chặn vượt scope vừa không lộ ra sự tồn tại của nó.
        //
        // Transaction mở TRƯỚC khi ghi: xem chú thích cùng nhóm ở GrantAssignmentAsync.
        var transaction = await BeginAtomicAsync(db, ct);
        CheckInAssignment? assignment;
        try
        {
            assignment = await assignments.RevokeAsync(assignmentId, org, DateTime.UtcNow, ct);
        }
        catch
        {
            await RollbackAsync(db, transaction, http);
            throw;
        }

        if (assignment is null)
        {
            await RollbackAsync(db, transaction, http);
            return Results.Json(
                new { error = "NotFound", errorCode = "ASSIGNMENT_NOT_FOUND" },
                statusCode: StatusCodes.Status404NotFound);
        }

        await WriteAuditAndCommitAsync(db, transaction, audit, "admission.assignment.revoked", "admission_assignment", actor, assignment.Id, new
        {
            staffUserId = assignment.StaffUserId,
            showId = assignment.ShowId,
            gateId = assignment.GateId,
            organizationId = assignment.OrganizationId,
            permission = assignment.Permission
        }, http, ct);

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

    private static async Task<IResult> ListAssignmentsAsync(
        Guid showId,
        HttpContext http,
        CheckInAssignmentStore assignments,
        ICurrentUserContext user,
        IOrgPermissionEvaluator permissions,
        IShowOrganizationResolver showOrganizations,
        CancellationToken ct)
    {
        var allowed = await DenyProvisioningAsync(user, http, permissions, ct, showId);
        if (allowed is not var (_, org)) return Forbidden();
        if (await AuthorizeShowAsync(showId, showOrganizations, org, ct) is { } denied) return denied;

        var items = await assignments.ListForShowAsync(showId, org, ct);
        return Results.Ok(new
        {
            showId,
            items = items.Select(assignment => new
            {
                assignment.Id,
                assignment.StaffUserId,
                assignment.ShowId,
                assignment.GateId,
                assignment.ValidFrom,
                assignment.ValidUntil,
                assignment.RevokedAt
            })
        });
    }

    private static async Task<IResult> ListOrganizationStaffAsync(
        HttpContext http,
        ICurrentUserContext user,
        IOrgPermissionEvaluator permissions,
        IOrganizationStaffDirectory staffDirectory,
        CancellationToken ct)
    {
        var allowed = await DenyProvisioningAsync(user, http, permissions, ct);
        if (allowed is not var (_, org)) return Forbidden();
        var items = await staffDirectory.ListActiveAsync(org, ct);
        return Results.Ok(new { items });
    }

    // ------------------------------------------------------------------
    // Cổng (gate) — provisioning của Operations, cùng policy/quyền/audit như assignment
    // ------------------------------------------------------------------

    /// <summary>Body tạo cổng. Mã và tên đều bắt buộc: đây là thứ nhân viên đọc ở cổng.</summary>
    public sealed record CreateGateRequest(string? Code, string? Name);

    public sealed record OfflineCheckInBundleRequest(Guid ShowId, Guid GateId);

    public sealed record OfflineCheckInStatusRequest(IReadOnlyList<Guid>? EventIds);

    private sealed record OfflineCheckInEventStatus(
        Guid EventId, Guid TicketId, string Outcome, DateTime? CheckedInAt, Guid? ConflictWithEventId);

    private static async Task<IResult> CreateGateAsync(
        Guid showId,
        CreateGateRequest request,
        HttpContext http,
        GateStore gates,
        AdmissionDbContext db,
        ICurrentUserContext user,
        IOrgPermissionEvaluator permissions,
        IShowOrganizationResolver showOrganizations,
        IAuditLogWriter audit,
        CancellationToken ct)
    {
        var allowed = await DenyProvisioningAsync(user, http, permissions, ct, showId);
        if (allowed is not var (actor, org)) return Forbidden("GATE_FORBIDDEN");

        // Show thuộc tổ chức khác: không tạo được cổng "vô danh" để rồi gán quyền vào.
        if (await AuthorizeShowAsync(showId, showOrganizations, org, ct) is { } denied) return denied;

        if (string.IsNullOrWhiteSpace(request.Code) || string.IsNullOrWhiteSpace(request.Name))
        {
            return BadRequestRequest("code and name are required.");
        }

        var code = GateStore.NormalizeCode(request.Code);
        var name = request.Name.Trim();
        if (code.Length > 64) return BadRequestRequest("code must be at most 64 characters.");
        if (name.Length > 128) return BadRequestRequest("name must be at most 128 characters.");

        // Transaction mở TRƯỚC khi ghi: tạo cổng mà không có vết ai tạo thì không rà soát được.
        var transaction = await BeginAtomicAsync(db, ct);
        try
        {
            var (outcome, gate) = await gates.CreateAsync(showId, code, name, actor, DateTime.UtcNow, ct);

            // Trùng mã đã bị chặn ở tầng ứng dụng (xem GateStore.CreateAsync): kết quả này
            // không phụ thuộc provider, nên 409 có nghĩa trên mọi hạ tầng.
            if (outcome != GateCreateOutcome.Created || gate is null)
            {
                await RollbackAsync(db, transaction, http);
                return Results.Json(
                    new { error = "Conflict", errorCode = "GATE_CODE_DUPLICATE" },
                    statusCode: StatusCodes.Status409Conflict);
            }

            await WriteAuditAndCommitAsync(
                db, transaction, audit, "admission.gate.created", "admission_gate", actor, gate.Id, new
                {
                    showId = gate.ShowId,
                    code = gate.Code,
                    name = gate.Name,
                    status = gate.Status.ToString()
                }, http, ct);

            return Results.Ok(GateView(gate));
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: "23505" })
        {
            // 23505 = unique_violation. Đường tới đây là trường hợp HAI request cùng lúc
            // cùng mã: cả hai đều qua bước kiểm tra trước rồi mới đụng nhau ở index. Bắt đúng
            // mã này để trả 409 có nghĩa; lỗi DB khác thì ném lên để không bị báo nhầm thành
            // "trùng mã" và che mất sự cố thật.
            await RollbackAsync(db, transaction, http);
            return Results.Json(
                new { error = "Conflict", errorCode = "GATE_CODE_DUPLICATE" },
                statusCode: StatusCodes.Status409Conflict);
        }
        catch
        {
            await RollbackAsync(db, transaction, http);
            throw;
        }
    }

    private static async Task<IResult> ListGatesAsync(
        Guid showId,
        HttpContext http,
        GateStore gates,
        ICurrentUserContext user,
        IOrgPermissionEvaluator permissions,
        IShowOrganizationResolver showOrganizations,
        CancellationToken ct)
    {
        var allowed = await DenyProvisioningAsync(user, http, permissions, ct, showId);
        if (allowed is not var (_, org)) return Forbidden("GATE_FORBIDDEN");

        if (await AuthorizeShowAsync(showId, showOrganizations, org, ct) is { } denied) return denied;

        var items = await gates.ListAsync(showId, ct);
        return Results.Ok(new { showId, items = items.Select(GateView) });
    }

    private static Task<IResult> DeactivateGateAsync(
        Guid gateId, HttpContext http, GateStore gates, AdmissionDbContext db, ICurrentUserContext user,
        IOrgPermissionEvaluator permissions, IShowOrganizationResolver showOrganizations,
        IAuditLogWriter audit, CancellationToken ct) =>
        SetGateStatusAsync(
            gateId, GateStatus.Inactive, "admission.gate.deactivated",
            http, gates, db, user, permissions, showOrganizations, audit, ct);

    private static Task<IResult> ActivateGateAsync(
        Guid gateId, HttpContext http, GateStore gates, AdmissionDbContext db, ICurrentUserContext user,
        IOrgPermissionEvaluator permissions, IShowOrganizationResolver showOrganizations,
        IAuditLogWriter audit, CancellationToken ct) =>
        SetGateStatusAsync(
            gateId, GateStatus.Active, "admission.gate.activated",
            http, gates, db, user, permissions, showOrganizations, audit, ct);

    /// <summary>
    /// Bật/vô hiệu hoá cổng. Không có nhánh xoá: cổng đã có lịch sử check-in là dữ liệu đối soát,
    /// và FK Restrict chặn xoá cứng ở tầng DB.
    /// </summary>
    private static async Task<IResult> SetGateStatusAsync(
        Guid gateId,
        GateStatus status,
        string auditAction,
        HttpContext http,
        GateStore gates,
        AdmissionDbContext db,
        ICurrentUserContext user,
        IOrgPermissionEvaluator permissions,
        IShowOrganizationResolver showOrganizations,
        IAuditLogWriter audit,
        CancellationToken ct)
    {
        var gateShowId = await db.Gates.AsNoTracking()
            .Where(g => g.Id == gateId).Select(g => (Guid?)g.ShowId).SingleOrDefaultAsync(ct);
        var allowed = await DenyProvisioningAsync(user, http, permissions, ct, gateShowId);
        if (allowed is not var (actor, org)) return Forbidden("GATE_FORBIDDEN");

        var gate = await gates.GetAsync(gateId, ct);
        if (gate is null) return GateNotFound();

        // Phạm vi tổ chức của CỔNG suy ra từ show của nó. Cổng thuộc show của tổ chức khác
        // trả 404 y hệt "không tồn tại" — cùng cách xử lý phân công, để không lộ ra sự tồn tại
        // của tài nguyên ngoài phạm vi.
        if (await AuthorizeShowAsync(gate.ShowId, showOrganizations, org, ct) is not null) return GateNotFound();

        var previous = gate.Status;
        var transaction = await BeginAtomicAsync(db, ct);
        Gate? changed;
        try
        {
            changed = await gates.SetStatusAsync(gateId, status, actor, DateTime.UtcNow, ct);
            await WriteAuditAndCommitAsync(
                db, transaction, audit, auditAction, "admission_gate", actor, gateId, new
                {
                    showId = gate.ShowId,
                    code = gate.Code,
                    previousStatus = previous.ToString(),
                    status = changed!.Status.ToString()
                }, http, ct);
        }
        catch
        {
            await RollbackAsync(db, transaction, http);
            throw;
        }

        return Results.Ok(GateView(changed!));
    }

    private static IResult GateNotFound() =>
        Results.Json(
            new { error = "NotFound", errorCode = "GATE_NOT_FOUND" },
            statusCode: StatusCodes.Status404NotFound);

    private static object GateView(Gate gate) => new
    {
        gate.Id,
        gate.ShowId,
        gate.Code,
        gate.Name,
        status = gate.Status.ToString(),
        gate.CreatedBy,
        gate.CreatedAt,
        gate.UpdatedAt
    };

    /// <summary>
    /// Xác nhận show thuộc đúng tổ chức đang hành động. <c>null</c> = được phép quản lý;
    /// không <c>null</c> là <see cref="IResult"/> cần trả thẳng ra.
    /// </summary>
    private static async Task<IResult?> AuthorizeShowAsync(
        Guid showId,
        IShowOrganizationResolver showOrganizations,
        Guid organization,
        CancellationToken ct)
    {
        // Không truy vết được (show không tồn tại, hoặc show mồ côi) — cùng kết luận.
        var showOrg = await showOrganizations.GetOrganizationIdAsync(showId, ct);
        if (showOrg is null)
        {
            return Results.Json(
                new { error = "NotFound", errorCode = "SHOW_NOT_FOUND" },
                statusCode: StatusCodes.Status404NotFound);
        }

        return showOrg == organization
            ? null
            : Results.Json(
                new { error = "Forbidden", errorCode = "SHOW_OUTSIDE_ORGANIZATION" },
                statusCode: StatusCodes.Status403Forbidden);
    }

    /// <summary>
    /// Mở transaction trước khi thay đổi phân công. Trả <c>null</c> với provider không quan hệ
    /// (test in-memory): không có transaction để mượn, đường đó chỉ tồn tại ở test.
    /// </summary>
    /// <summary>Giờ thật của máy chủ CSDL ngay lúc gọi, kể cả giữa transaction (CURRENT_TIMESTAMP đứng yên).</summary>
    private static async Task<DateTime> ReadClockNowAsync(AdmissionDbContext db, CancellationToken ct)
    {
        if (!db.Database.IsRelational()) return DateTime.UtcNow;
        var values = await db.Database.SqlQueryRaw<DateTime>("SELECT clock_timestamp() AS \"Value\"").ToListAsync(ct);
        return values.Count == 0 ? DateTime.UtcNow : DateTime.SpecifyKind(values[0], DateTimeKind.Utc);
    }

    private static async Task<DateTime> ReadDatabaseNowAsync(AdmissionDbContext db, CancellationToken ct)
    {
        if (!db.Database.IsRelational()) return DateTime.UtcNow;
        var values = await db.Database.SqlQueryRaw<DateTime>("SELECT CURRENT_TIMESTAMP AS \"Value\"")
            .ToListAsync(ct);
        return values.Count == 0 ? DateTime.UtcNow : DateTime.SpecifyKind(values[0], DateTimeKind.Utc);
    }

    private static DateTime AsUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };

    private static async Task<IDbContextTransaction?> BeginAtomicAsync(AdmissionDbContext db, CancellationToken ct) =>
        db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;

    /// <summary>
    /// Ánh xạ kết quả tra cổng sang mã lỗi đã công bố. Dùng CHUNG cho lần tra trước transaction
    /// và lần tra dưới khoá bên trong nó, để "cổng bị đóng giữa chừng" trả ra đúng mã như khi
    /// cổng vốn đã đóng — không phải một mã lạ phát sinh từ đường khoá.
    /// </summary>
    private static IResult GateDenied(GateLookup lookup) => lookup switch
    {
        GateLookup.NotFound => Results.Json(
            new { error = "NotFound", errorCode = "GATE_NOT_FOUND" },
            statusCode: StatusCodes.Status404NotFound),

        GateLookup.OtherShow => Results.Json(
            new { error = "ValidationError", errorCode = "GATE_BELONGS_TO_ANOTHER_SHOW" },
            statusCode: StatusCodes.Status422UnprocessableEntity),

        GateLookup.Inactive => Results.Json(
            new { error = "Conflict", errorCode = "GATE_INACTIVE" },
            statusCode: StatusCodes.Status409Conflict),

        _ => Results.Json(
            new { error = "Forbidden", errorCode = "GATE_FORBIDDEN" },
            statusCode: StatusCodes.Status403Forbidden)
    };

    /// <summary>Huỷ transaction khi có việc; im lặng vì dispose đã rollback rồi.</summary>
    private static async Task RollbackAsync(
        AdmissionDbContext db, IDbContextTransaction? transaction, HttpContext http)
    {
        if (transaction is null) return;
        try
        {
            await transaction.RollbackAsync(http.RequestAborted);
        }
        catch (Exception ex)
        {
            http.RequestServices.GetRequiredService<ILoggerFactory>()
                .CreateLogger("Ticketing.Admission.Provisioning")
                .LogError(ex, "Không rollback được transaction provisioning");
        }
    }

    /// <summary>
    /// Ghi vết thao tác provisioning và COMMIT — transaction phải mở từ trước khi ghi phân công.
    ///
    /// <para>Khác cách cũ (ghi sau, lỗi thì log rồi trả 200): cấp quyền quét vé là nâng quyền,
    /// nên phân công mà không có vết thì không ai rà soát được ai đã cấp. Ghi và cấp phải
    /// cùng thành công hoặc cùng không.</para>
    ///
    /// <para>Cần Postgres: <c>WriteInTransactionAsync</c> nhận Npgsql transaction. Với provider
    /// không quan hệ (test in-memory) thì không có transaction để mượn, nên ghi best-effort và
    /// log — đường này chỉ tồn tại ở test, production luôn là Postgres.</para>
    /// </summary>
    private static async Task WriteAuditAndCommitAsync(
        AdmissionDbContext db,
        IDbContextTransaction? transaction,
        IAuditLogWriter audit,
        string action,
        string resourceType,
        Guid actorId,
        Guid targetId,
        object metadata,
        HttpContext http,
        CancellationToken ct)
    {
        var entry = new Ticketing.Infrastructure.Auditing.AuditLogEntry(
            Guid.NewGuid(),
            actorId,
            action,
            resourceType,
            targetId.ToString(),
            new AuditMetadata(new Dictionary<string, object?> { ["scope"] = metadata }),
            http.Connection.RemoteIpAddress?.ToString(),
            http.Request.Headers.UserAgent.ToString(),
            DateTimeOffset.UtcNow);

        if (transaction is not null)
        {
            // Chỉ Npgsql đi được chỗ này; provider quan hệ khác sẽ ném ở dòng cast, đúng thay vì
            // im lặng ghi audit ngoài transaction rồi báo thành công.
            await audit.WriteInTransactionAsync(
                entry,
                (NpgsqlConnection)db.Database.GetDbConnection(),
                (NpgsqlTransaction)transaction.GetDbTransaction(),
                ct);
            // Commit ở đây mới đưa cả PHÂN CÔNG (đã SaveChanges lúc trước) và AUDIT vào DB.
            await transaction.CommitAsync(ct);
            return;
        }

        try
        {
            await audit.WriteAsync(entry, ct);
        }
        catch (Exception ex)
        {
            http.RequestServices.GetRequiredService<ILoggerFactory>()
                .CreateLogger("Ticketing.Admission.Audit")
                .LogError(ex, "Không ghi được audit {Action} cho assignment {AssignmentId}", action, targetId);
        }
    }

    /// <summary>
    /// Chỉ Operations được cấp/thu hồi assignment, và chỉ trong phạm vi tổ chức của họ.
    ///
    /// <para><b>Không dùng <c>ICurrentUserContext.HasPermission</c>.</b> Hàm đó đọc claim
    /// <c>permissions</c>, mà token của hệ thống <b>không bao giờ phát hành</c> (xem
    /// <c>OpenIddictController</c>: chỉ có sub/email/auth_strength/acr/amr/roles). Cách cũ vì
    /// thế luôn trả false và hai endpoint này chết trước khi kịp kiểm tra tổ chức. Quyền thật
    /// phải hỏi Identity với (userId, orgId) — cùng đường <c>RequirePermission</c> của Catalog đi,
    /// và nó tự kiểm tra actor có phải thành viên active của tổ chức hay không.</para>
    ///
    /// <para>Tổ chức lấy từ header <c>X-Organization-Id</c>, KHÔNG lấy từ body: lấy từ body thì
    /// người gọi tự chọn tổ chức mà mình được quyền — đúng lỗ hổng cần chặn.</para>
    /// </summary>
    private static async Task<(Guid Actor, Guid Organization)?> DenyProvisioningAsync(
        ICurrentUserContext user,
        HttpContext http,
        IOrgPermissionEvaluator permissions,
        CancellationToken ct,
        Guid? showId = null)
    {
        if (user.UserId is not Guid actor || OrganizationContext.TryRead(http) is not Guid org)
        {
            // Thiếu header tổ chức cũng là 403 cùng mã: lộ rằng endpoint đòi tổ chức sẽ
            // giúp kẻ đoán, mà quyền lẫn membership đều đã bị Identity từ chối rồi.
            return null;
        }

        if (await permissions.HasPermissionAsync(actor, AdmissionPermissions.AssignmentManage, org, ct))
            return (actor, org);

        // Nhân sự sự kiện (flag bật): event.gates.manage trên sự kiện của show thay cho quyền tổ
        // chức. Show của tổ chức khác vẫn bị AuthorizeShowAsync chặn ở bước sau.
        return showId is Guid show && await HasEventGatePermissionAsync(http, actor, show, ct)
            ? (actor, org)
            : null;
    }

    private static async Task<bool> HasEventGatePermissionAsync(HttpContext http, Guid actor, Guid showId, CancellationToken ct)
    {
        var services = http.RequestServices;
        if (services.GetService(typeof(IFeatureFlags)) is not IFeatureFlags features
            || !features.IsEnabled(FeatureNames.EventMembershipV1))
            return false;
        if (services.GetService(typeof(IEventRouteResolver)) is not IEventRouteResolver routes
            || services.GetService(typeof(IEventAccessEvaluator)) is not IEventAccessEvaluator access)
            return false;
        return await routes.ResolveEventIdAsync(EventRouteKind.Show, showId, ct) is Guid eventId
            && await access.CanAsync(actor, eventId, EventPermissions.GatesManage, ct);
    }

    /// <summary>
    /// Flag bật: người được xếp ca phải là nhân sự soát vé còn hiệu lực của sự kiện. Trả về lần
    /// tham gia làm căn cứ để ghi lên ca và kẹp hạn; null khi flag tắt (quy tắc cũ).
    /// </summary>
    private static async Task<(ScannerEligibility? Eligibility, IResult? Denied)> RequireEventScannerAsync(
        HttpContext http, Guid staffUserId, Guid showId, Guid org, DateTime at, CancellationToken ct)
    {
        var services = http.RequestServices;
        if (services.GetService(typeof(IFeatureFlags)) is not IFeatureFlags features
            || !features.IsEnabled(FeatureNames.EventMembershipV1))
            return (null, null);
        var eligibility = services.GetService(typeof(IEventStaffDirectory)) is IEventStaffDirectory directory
            ? await directory.GetScannerEligibilityAsync(staffUserId, showId, at, ct)
            : ScannerEligibility.Denied("directory_unavailable");
        if (!eligibility.Eligible || eligibility.OrganizationId != org || eligibility.EventMemberId is null)
            return (null, NotEventScanner());
        return (eligibility, null);
    }

    private static IResult NotEventScanner() => Results.Json(
        new { error = "ValidationError", errorCode = "STAFF_NOT_EVENT_SCANNER" },
        statusCode: StatusCodes.Status422UnprocessableEntity);

    private static IResult Forbidden(string errorCode = "ASSIGNMENT_FORBIDDEN") =>
        Results.Json(
            new { error = "Forbidden", errorCode },
            statusCode: StatusCodes.Status403Forbidden);

    private static IResult BadRequestRequest(string detail) =>
        Results.Json(
            new { error = "ValidationError", errorCode = "VALIDATION_ERROR", detail },
            statusCode: StatusCodes.Status400BadRequest);
}
