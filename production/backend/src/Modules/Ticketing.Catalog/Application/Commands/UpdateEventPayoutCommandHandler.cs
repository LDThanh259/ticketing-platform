using Ticketing.Catalog.Application.Abstractions;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Core.Contracts.EventAccess;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;

namespace Ticketing.Catalog.Application.Commands;

public sealed record UpdateEventPayoutCommand(
    Guid EventId,
    Guid ActorId,
    Guid OrganizationId,
    string? BankName,
    string? BankAccountNumber,
    string? BankAccountHolder,
    string? BankBranch);

/// <summary>
/// Sửa tài khoản nhận tiền tách khỏi PUT sự kiện để cấp riêng quyền <see cref="EventPermissions.PayoutUpdate"/>.
/// </summary>
public sealed class UpdateEventPayoutCommandHandler(ICatalogRepository repository, EventScope? scope = null)
{
    private readonly EventScope _scope = scope ?? EventScope.Legacy(repository);

    public async Task<Event> HandleAsync(UpdateEventPayoutCommand command, CancellationToken ct = default)
    {
        if (command.OrganizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");
        var (eventAggregate, grant) = await _scope.LoadAsync(
            command.EventId, command.ActorId, command.OrganizationId, EventPermissions.PayoutUpdate, ct);

        Event? updated = null;
        await repository.CommitEventAsync(
            eventAggregate.Id,
            eventAggregate.VenueId,
            current =>
            {
                grant.Ensure(current);
                try
                {
                    current.UpdatePayoutAccount(
                        command.BankName, command.BankAccountNumber, command.BankAccountHolder, command.BankBranch);
                }
                catch (InvalidOperationException ex)
                {
                    throw new ConflictException(BusinessErrorCodes.EventNotEditable, ex.Message);
                }
                catch (ArgumentException ex)
                {
                    throw new ValidationException(BusinessErrorCodes.ValidationError, ex.Message);
                }
                updated = current;
                return Task.CompletedTask;
            },
            (_, _, _) => Task.CompletedTask,
            ct);
        return updated!;
    }
}
