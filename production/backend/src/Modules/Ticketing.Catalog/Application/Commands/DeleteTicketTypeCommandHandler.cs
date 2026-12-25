using Ticketing.Catalog.Application;
using Ticketing.Core.Contracts.EventAccess;
using Microsoft.EntityFrameworkCore;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;

namespace Ticketing.Catalog.Application.Commands;

public sealed record DeleteTicketTypeCommand(
    Guid TicketTypeId,
    Guid ActorId,
    Guid OrganizationId);

public sealed class DeleteTicketTypeCommandHandler(CatalogDbContext db, EventScope? scope = null)
{
    private readonly EventScope _scope = scope ?? EventScope.Legacy(new CatalogRepository(db));

    public async Task HandleAsync(DeleteTicketTypeCommand command, CancellationToken ct = default)
    {
        if (command.OrganizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");

        await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        try
        {
            var eventId = await db.Events
                .Where(e => e.Shows.Any(s => s.TicketTypes.Any(t => t.Id == command.TicketTypeId)))
                .Select(e => e.Id)
                .FirstOrDefaultAsync(ct);

            if (eventId == Guid.Empty)
                throw new NotFoundException(BusinessErrorCodes.TicketTypeNotFound, $"Ticket type {command.TicketTypeId} not found.");

            // 1. Khóa aggregate sự kiện để đồng bộ với tiến trình Publish/Review (Finding 2)
            if (db.Database.IsRelational())
            {
                await db.Events
                    .FromSqlInterpolated($"SELECT * FROM events WHERE \"Id\" = {eventId} FOR UPDATE")
                    .SingleOrDefaultAsync(ct);
            }

            var ev = await db.Events
                .Include(e => e.Shows)
                    .ThenInclude(s => s.TicketTypes)
                        .ThenInclude(t => t.SeatAllocations)
                .FirstOrDefaultAsync(e => e.Id == eventId, ct)
                ?? throw new NotFoundException(BusinessErrorCodes.TicketTypeNotFound, $"Ticket type {command.TicketTypeId} not found.");

            await _scope.EnsureAsync(ev, command.ActorId, command.OrganizationId, EventPermissions.TicketTypesManage, ct);

            if (ev.Status != EventStatus.Draft)
            {
                throw new ConflictException(
                    BusinessErrorCodes.EventNotEditable,
                    "Chỉ có thể xóa hạng vé khi sự kiện còn ở trạng thái nháp (Draft).");
            }

            var show = ev.Shows.First(s => s.TicketTypes.Any(t => t.Id == command.TicketTypeId));
            var ticket = show.TicketTypes.First(t => t.Id == command.TicketTypeId);

            if (ticket.Status != TicketTypeStatus.Scheduled)
            {
                throw new ConflictException(
                    BusinessErrorCodes.ShowNotEditable,
                    $"Không thể xóa hạng vé ở trạng thái {ticket.Status}.");
            }

            show.RemoveTicketType(command.TicketTypeId);
            await db.SaveChangesAsync(ct);

            if (tx is not null)
            {
                await tx.CommitAsync(ct);
            }
        }
        catch
        {
            if (tx is not null)
            {
                await tx.RollbackAsync(ct);
            }
            throw;
        }
    }
}
