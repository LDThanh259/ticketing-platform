using System.Text.Json;
using Ticketing.Core.Contracts.IntegrationEvents;
using Ticketing.Infrastructure.Outbox;

namespace Ticketing.Catalog.Application.EventMembers;

/// <summary>
/// Thành viên rời BTC: kết thúc phân công nội bộ của họ trên mọi sự kiện của tổ chức. Chạy lại
/// không ghi thêm gì nên an toàn khi outbox giao lại.
/// </summary>
public sealed class OrganizationMemberLeftConsumer(
    EventMembershipService memberships,
    ILogger<OrganizationMemberLeftConsumer> logger) : IOutboxMessageConsumer
{
    public const string Name = "catalog:organization-member-left";

    public string EventType => EventMembershipEventTypes.OrganizationMemberLeft;

    public string ConsumerName => Name;

    public async Task HandleAsync(OutboxMessage message, CancellationToken ct)
    {
        OrganizationMemberLeftIntegrationEvent? evt;
        try
        {
            evt = JsonSerializer.Deserialize<OrganizationMemberLeftIntegrationEvent>(message.PayloadJson);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or FormatException)
        {
            throw new OutboxPermanentException($"Cannot deserialize OrganizationMemberLeft message {message.Id}.", ex);
        }
        if (evt is null || evt.OrganizationId == Guid.Empty || evt.UserId == Guid.Empty)
            throw new OutboxPermanentException($"OrganizationMemberLeft message {message.Id} has no organization or user.");

        var revoked = await memberships.RevokeForOrganizationLeftAsync(
            evt.OrganizationId, evt.UserId, evt.MembershipGeneration, evt.OccurredAt, ct);
        logger.LogInformation(
            "Revoked {Count} event staff assignments after user {UserId} left organization {OrganizationId}.",
            revoked, evt.UserId, evt.OrganizationId);
    }
}
