namespace Ticketing.Core.Contracts.EventAccess;

/// <summary>Loại id trên route mà <see cref="EventPermissionAttribute"/> đọc để tìm sự kiện.</summary>
public enum EventRouteKind
{
    Event,
    Show,
    TicketType,
}

/// <summary>
/// Đặt cạnh <see cref="RequirePermissionAttribute"/> của một endpoint thuộc về một sự kiện. Khi
/// <see cref="Abstractions.FeatureNames.EventMembershipV1"/> bật, policy <c>RequirePermission</c>
/// chấp nhận người có <see cref="Permission"/> trên sự kiện đó (theo
/// <see cref="IEventAccessEvaluator"/>) dù không có quyền tổ chức cũ; nếu không, xét quyền tổ chức
/// như cũ. Handler vẫn phải tự kiểm phạm vi sự kiện; attribute này chỉ mở cửa policy.
/// <para><see cref="RouteKey"/> rỗng: endpoint cấp tổ chức (danh sách); cho qua khi người dùng có
/// quyền đó trên ít nhất một sự kiện của tổ chức trên header.</para>
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false)]
public sealed class EventPermissionAttribute(string permission, string routeKey = "eventId", EventRouteKind kind = EventRouteKind.Event) : Attribute
{
    public string Permission { get; } = permission;
    public string RouteKey { get; } = routeKey;
    public EventRouteKind Kind { get; } = kind;
}

/// <summary>Catalog tìm sự kiện chứa một show hoặc loại vé, cho policy ở module khác.</summary>
public interface IEventRouteResolver
{
    Task<Guid?> ResolveEventIdAsync(EventRouteKind kind, Guid id, CancellationToken cancellationToken = default);
}
