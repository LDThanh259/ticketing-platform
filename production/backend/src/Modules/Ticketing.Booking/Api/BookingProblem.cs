using Microsoft.AspNetCore.Http;
using Ticketing.Booking.Application.Commands;
using Ticketing.Core.Resources;
using Ticketing.Infrastructure.Middleware;

namespace Ticketing.Booking.Api;

/// <summary>
/// Adapter BookingErrorCode → Problem Details.
///
/// Đây là public adapter mà docs/00-tong-quan/hop-dong-chung.md:116 nói là chưa có:
/// mỗi ordinal của enum KHÔNG phải code HTTP, phải cấp số duy nhất từ BusinessErrorCodes.
/// Body luôn có <c>code</c> (số nguyên, quy ước chung của repo) và
/// <c>errorCode</c> (tên SCREAMING_SNAKE ổn định) để client không phải đoán mò.
///
/// Phân biệt quan trọng cho client (task: "không để client nhầm một attempt chưa rõ
/// kết quả thành thất bại chắc chắn"):
///   - INVENTORY_UNAVAILABLE / HOLD_EXPIRED / PRICE_CHANGED ... = kết quả CHẮC CHẮN,
///     không có side effect, retry với key mới hoặc sửa lựa chọn.
///   - CONCURRENT_MODIFICATION = attempt trước CÙNG idempotency key còn đang chạy;
///     phải retry lại với CHÍNH key cũ. Được gắn thêm header Retry-After.
/// </summary>
public static class BookingProblem
{
    /// <summary>Header báo client retry sau khi gặp CONCURRENT_MODIFICATION.</summary>
    public const string RetryAfterHeader = "Retry-After";

    private const int RetryAfterSeconds = 1;

    public static IResult Result(
        HttpContext http,
        BookingErrorCode code,
        string? detail = null,
        IReadOnlyDictionary<string, object?>? extensions = null)
    {
        var (status, numericCode, name) = Map(code);

        if (code == BookingErrorCode.ConcurrentModification)
        {
            http.Response.Headers[RetryAfterHeader] = RetryAfterSeconds.ToString();
        }

        var payload = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["errorCode"] = name
        };
        if (extensions is not null)
        {
            foreach (var (key, value) in extensions)
            {
                payload[key] = value;
            }
        }

        return ApiProblem.Problem(http, status, numericCode, detail, payload);
    }

    public static IResult Validation(HttpContext http, string detail) =>
        ApiProblem.Problem(
            http,
            StatusCodes.Status400BadRequest,
            BusinessErrorCodes.ValidationError,
            detail,
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["errorCode"] = "VALIDATION_ERROR" });

    public static IResult Unauthorized(HttpContext http) =>
        ApiProblem.Problem(
            http,
            StatusCodes.Status401Unauthorized,
            BusinessErrorCodes.Unauthorized,
            "Authenticated session required.",
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["errorCode"] = "AUTH_REQUIRED" });

    /// <summary>
    /// 404 dùng chung cho "không tồn tại" và "thuộc actor khác" — body/message giống hệt
    /// nhau để không tiết lộ sự tồn tại của tài nguyên (BOOKING-004/005/007).
    /// </summary>
    public static IResult NotFound(HttpContext http) =>
        ApiProblem.Problem(
            http,
            StatusCodes.Status404NotFound,
            BusinessErrorCodes.NotFound,
            "Resource not found.",
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["errorCode"] = "NOT_FOUND" });

    /// <summary>Đơn đã thanh toán, đã hủy hoặc hết hạn giữ chỗ: không còn gì để chuyển khoản.</summary>
    public static IResult OrderNotPayable(HttpContext http) =>
        ApiProblem.Problem(
            http,
            StatusCodes.Status409Conflict,
            BusinessErrorCodes.Conflict,
            "Order is no longer awaiting payment.",
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["errorCode"] = "ORDER_NOT_PAYABLE" });

    public static (int Status, int Code, string Name) Map(BookingErrorCode code) => code switch
    {
        BookingErrorCode.InventoryUnavailable =>
            (StatusCodes.Status409Conflict, BusinessErrorCodes.InventoryUnavailable, "INVENTORY_UNAVAILABLE"),
        BookingErrorCode.HoldExpired =>
            (StatusCodes.Status409Conflict, BusinessErrorCodes.InventoryHoldExpired, "HOLD_EXPIRED"),
        BookingErrorCode.HoldExpiringTooSoon =>
            (StatusCodes.Status409Conflict, BusinessErrorCodes.InventoryHoldExpired, "HOLD_EXPIRING_TOO_SOON"),
        // Không bao giờ trả 403/409 cho hold của actor khác: đi qua 404 để không lộ tồn tại.
        BookingErrorCode.HoldNotOwned =>
            (StatusCodes.Status404NotFound, BusinessErrorCodes.NotFound, "NOT_FOUND"),
        BookingErrorCode.OrderAlreadyCreated =>
            (StatusCodes.Status409Conflict, BusinessErrorCodes.OrderAlreadyCreated, "ORDER_ALREADY_CREATED"),
        BookingErrorCode.HoldNotActive =>
            (StatusCodes.Status409Conflict, BusinessErrorCodes.HoldNotActive, "HOLD_NOT_ACTIVE"),
        BookingErrorCode.ActiveHoldExists =>
            (StatusCodes.Status409Conflict, BusinessErrorCodes.ActiveHoldExists, "ACTIVE_HOLD_EXISTS"),
        BookingErrorCode.PendingOrderExists =>
            (StatusCodes.Status409Conflict, BusinessErrorCodes.ActiveHoldExists, "PENDING_ORDER_EXISTS"),
        BookingErrorCode.PriceChanged =>
            (StatusCodes.Status409Conflict, BusinessErrorCodes.PriceChanged, "PRICE_CHANGED"),
        BookingErrorCode.FeePolicyUnavailable =>
            (StatusCodes.Status503ServiceUnavailable, BusinessErrorCodes.FeePolicyUnavailable, "FEE_POLICY_UNAVAILABLE"),
        BookingErrorCode.FeeExceedsTicketSubtotal =>
            (StatusCodes.Status409Conflict, BusinessErrorCodes.FeeExceedsTicketSubtotal, "FEE_EXCEEDS_TICKET_SUBTOTAL"),
        BookingErrorCode.IdempotencyKeyReused =>
            (StatusCodes.Status409Conflict, BusinessErrorCodes.IdempotencyKeyReused, "IDEMPOTENCY_KEY_REUSED"),
        BookingErrorCode.ConcurrentModification =>
            (StatusCodes.Status409Conflict, BusinessErrorCodes.ConcurrentModification, "CONCURRENT_MODIFICATION"),
        BookingErrorCode.DuplicateSeatInRequest =>
            (StatusCodes.Status400BadRequest, BusinessErrorCodes.DuplicateSeatInRequest, "DUPLICATE_SEAT_IN_REQUEST"),
        BookingErrorCode.OrderQuantityOutOfRange =>
            (StatusCodes.Status400BadRequest, BusinessErrorCodes.OrderQuantityOutOfRange, "ORDER_QUANTITY_OUT_OF_RANGE"),
        BookingErrorCode.TicketTypeNotFound =>
            (StatusCodes.Status409Conflict, BusinessErrorCodes.TicketTypeNotActive, "TICKET_TYPE_NOT_ACTIVE"),
        BookingErrorCode.TicketTypeNotActive =>
            (StatusCodes.Status409Conflict, BusinessErrorCodes.TicketTypeNotActive, "TICKET_TYPE_NOT_ACTIVE"),
        BookingErrorCode.IdempotencyReplayUnavailable =>
            (StatusCodes.Status409Conflict, BusinessErrorCodes.Conflict, "IDEMPOTENCY_REPLAY_UNAVAILABLE"),
        BookingErrorCode.Validation =>
            (StatusCodes.Status400BadRequest, BusinessErrorCodes.ValidationError, "VALIDATION_ERROR"),
        _ => (StatusCodes.Status500InternalServerError, BusinessErrorCodes.InternalError, "INTERNAL_ERROR")
    };
}
