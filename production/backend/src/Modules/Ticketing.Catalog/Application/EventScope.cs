using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Core.Contracts.EventAccess;

namespace Ticketing.Catalog.Application;

/// <summary>
/// Kết quả kiểm quyền trên một sự kiện, dùng lại trong giao dịch khi aggregate được đọc lại.
/// <see cref="RequiredOrganizerId"/> chỉ có khi flag tắt: quy tắc cũ "chỉ người tạo".
/// </summary>
public sealed record EventGrant(Guid EventId, Guid OrganizationId, Guid? RequiredOrganizerId)
{
    public bool Covers(Event aggregate) =>
        aggregate.Id == EventId
        && (OrganizationId == Guid.Empty || aggregate.OrganizationId == OrganizationId)
        && (RequiredOrganizerId is null || aggregate.OrganizerId == RequiredOrganizerId);

    /// <summary>Aggregate đọc lại trong giao dịch phải vẫn đúng sự kiện và tổ chức đã kiểm.</summary>
    public void Ensure([System.Diagnostics.CodeAnalysis.NotNull] Event? aggregate)
    {
        if (aggregate is null) throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event {EventId} not found.");
        if (!Covers(aggregate)) throw new ForbiddenException(BusinessErrorCodes.EventNotOwned, "Event is outside the actor scope.");
    }
}

/// <summary>
/// Một chỗ duy nhất quyết định "người này được làm thao tác này trên sự kiện này không" cho các
/// handler của Catalog.
/// <list type="bullet">
/// <item>Flag <see cref="FeatureNames.EventMembershipV1"/> tắt: giữ nguyên quy tắc cũ, chỉ người
/// tạo trong đúng tổ chức (quyền tổ chức đã được policy endpoint kiểm).</item>
/// <item>Flag bật: hỏi <see cref="IEventAccessEvaluator"/>. Sự kiện phải thuộc tổ chức trên header;
/// không có quyền nào trên sự kiện thì 404, có quyền khác mà thiếu quyền cần thì 403.</item>
/// </list>
/// </summary>
public sealed class EventScope(ICatalogRepository repository, IEventAccessEvaluator? access, IFeatureFlags? features)
{
    /// <summary>Quy tắc cũ, cho handler dựng trực tiếp (test, công cụ) không qua DI.</summary>
    public static EventScope Legacy(ICatalogRepository repository) => new(repository, null, null);

    public bool MembershipEnabled => access is not null && features?.IsEnabled(FeatureNames.EventMembershipV1) == true;

    /// <summary>Kiểm quyền rồi đọc aggregate đầy đủ (show, loại vé) để sửa.</summary>
    public async Task<(Event Event, EventGrant Grant)> LoadAsync(
        Guid eventId, Guid actorId, Guid organizationId, string permission, CancellationToken ct)
    {
        RequireOrganization(organizationId);
        if (!MembershipEnabled)
        {
            // Hành vi cũ: sự kiện của người khác trả 404 như không tồn tại.
            var own = await repository.GetEventForOrganizerAsync(eventId, actorId, organizationId, ct)
                ?? throw NotFound(eventId);
            return (own, new EventGrant(own.Id, organizationId, actorId));
        }

        var grant = await AuthorizeAsync(eventId, actorId, organizationId, permission, ct);
        var aggregate = await repository.GetEventInOrganizationAsync(eventId, organizationId, ct) ?? throw NotFound(eventId);
        return (aggregate, grant);
    }

    /// <summary>
    /// Kiểm quyền không đọc aggregate. Flag tắt thì sự kiện của người khác trả 403
    /// <c>EventNotOwned</c>, đúng như các handler đi từ show hay loại vé trước đây.
    /// </summary>
    /// <param name="organizationOptional">Vài đường cũ cho phép thiếu header tổ chức: khi đó chỉ
    /// xét người tạo (flag tắt) hoặc lấy tổ chức của chính sự kiện (flag bật).</param>
    public async Task<EventGrant> AuthorizeAsync(
        Guid eventId, Guid actorId, Guid organizationId, string permission, CancellationToken ct,
        bool organizationOptional = false)
    {
        if (!organizationOptional) RequireOrganization(organizationId);
        var ownership = await repository.GetEventOwnershipAsync(eventId, ct) ?? throw NotFound(eventId);
        if (!MembershipEnabled)
        {
            if (ownership.OrganizerId != actorId || (organizationId != Guid.Empty && ownership.OrganizationId != organizationId))
                throw new ForbiddenException(BusinessErrorCodes.EventNotOwned, "Organizer does not own this event.");
            return new EventGrant(eventId, organizationId, actorId);
        }

        if (organizationId == Guid.Empty) organizationId = ownership.OrganizationId;
        if (ownership.OrganizationId != organizationId)
            throw new ForbiddenException(BusinessErrorCodes.EventNotOwned, "Event is outside the actor scope.");
        var dto = await access!.GetAccessAsync(actorId, eventId, ct);
        if (dto is null || dto.Permissions.Count == 0) throw NotFound(eventId);
        if (!dto.Has(permission))
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Missing event permission.");
        return new EventGrant(eventId, organizationId, null);
    }

    /// <summary>
    /// Cho handler đã đọc aggregate (thường trong giao dịch có khóa). Flag tắt kiểm ngay trên
    /// aggregate như mã cũ, không thêm truy vấn.
    /// </summary>
    public async Task EnsureAsync(
        Event aggregate, Guid actorId, Guid organizationId, string permission, CancellationToken ct,
        bool organizationOptional = false)
    {
        if (!MembershipEnabled)
        {
            if (!organizationOptional) RequireOrganization(organizationId);
            if (aggregate.OrganizerId != actorId || (organizationId != Guid.Empty && aggregate.OrganizationId != organizationId))
                throw new ForbiddenException(BusinessErrorCodes.EventNotOwned, "Organizer does not own this event.");
            return;
        }
        (await AuthorizeAsync(aggregate.Id, actorId, organizationId, permission, ct, organizationOptional)).Ensure(aggregate);
    }

    /// <summary>Có quyền <paramref name="permission"/> không, không ném lỗi. Flag tắt: người tạo có mọi quyền như cũ.</summary>
    public async Task<bool> CanAsync(Guid eventId, Guid actorId, string permission, CancellationToken ct) =>
        !MembershipEnabled || await access!.CanAsync(actorId, eventId, permission, ct);

    /// <summary>
    /// Sự kiện người dùng thấy trong danh sách "của tôi": flag tắt là null (người gọi lọc theo
    /// người tạo như cũ), flag bật là tập id theo mọi nguồn trong tổ chức.
    /// </summary>
    public Task<IReadOnlyCollection<Guid>?> VisibleEventIdsAsync(Guid actorId, Guid organizationId, CancellationToken ct) =>
        AccessibleEventIdsAsync(actorId, organizationId, EventPermissions.Read, ct);

    /// <summary>Null khi flag tắt (dùng quy tắc người tạo); ngược lại các sự kiện có quyền đó.</summary>
    public async Task<IReadOnlyCollection<Guid>?> AccessibleEventIdsAsync(
        Guid actorId, Guid organizationId, string permission, CancellationToken ct)
    {
        RequireOrganization(organizationId);
        if (!MembershipEnabled) return null;
        return await access!.AccessibleEventIdsAsync(actorId, organizationId, permission, ct);
    }

    private static void RequireOrganization(Guid organizationId)
    {
        if (organizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
    }

    private static NotFoundException NotFound(Guid eventId) =>
        new(BusinessErrorCodes.EventNotFound, $"Event {eventId} not found.");
}

/// <summary>Cho policy endpoint tìm sự kiện từ show hoặc loại vé trên route.</summary>
public sealed class CatalogEventRouteResolver(ICatalogRepository repository) : IEventRouteResolver
{
    public Task<Guid?> ResolveEventIdAsync(EventRouteKind kind, Guid id, CancellationToken cancellationToken = default) => kind switch
    {
        EventRouteKind.Event => Task.FromResult<Guid?>(id),
        EventRouteKind.Show => repository.GetEventIdByShowIdAsync(id, cancellationToken),
        EventRouteKind.TicketType => repository.GetEventIdByTicketTypeIdAsync(id, cancellationToken),
        _ => Task.FromResult<Guid?>(null),
    };
}
