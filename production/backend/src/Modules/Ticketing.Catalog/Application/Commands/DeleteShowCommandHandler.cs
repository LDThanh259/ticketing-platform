using Ticketing.Catalog.Application;
using Ticketing.Core.Contracts.EventAccess;
using Microsoft.EntityFrameworkCore;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;

namespace Ticketing.Catalog.Application.Commands;

public sealed record DeleteShowCommand(
    Guid ShowId,
    Guid ActorId,
    Guid OrganizationId);

public sealed class DeleteShowCommandHandler(CatalogDbContext db, EventScope? scope = null)
{
    private readonly EventScope _scope = scope ?? EventScope.Legacy(new CatalogRepository(db));

    public async Task HandleAsync(DeleteShowCommand command, CancellationToken ct = default)
    {
        if (command.OrganizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");

        await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        try
        {
            var eventId = await db.Events
                .Where(e => e.Shows.Any(s => s.Id == command.ShowId))
                .Select(e => e.Id)
                .FirstOrDefaultAsync(ct);

            if (eventId == Guid.Empty)
                throw new NotFoundException(BusinessErrorCodes.ShowNotFound, $"Show {command.ShowId} not found.");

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
                .FirstOrDefaultAsync(e => e.Id == eventId, ct)
                ?? throw new NotFoundException(BusinessErrorCodes.ShowNotFound, $"Show {command.ShowId} not found.");

            await _scope.EnsureAsync(ev, command.ActorId, command.OrganizationId, EventPermissions.ShowsManage, ct);

            if (ev.Status != EventStatus.Draft)
            {
                throw new ConflictException(
                    BusinessErrorCodes.EventNotEditable,
                    "Chỉ có thể xóa suất diễn khi sự kiện còn ở trạng thái nháp (Draft).");
            }

            var show = ev.Shows.First(s => s.Id == command.ShowId);

            if (show.Status != ShowStatus.Scheduled)
            {
                throw new ConflictException(
                    BusinessErrorCodes.ShowNotEditable,
                    $"Không thể xóa suất diễn ở trạng thái {show.Status}.");
            }

            if (show.TicketTypes.Any(t => t.Status is not (TicketTypeStatus.Scheduled or TicketTypeStatus.Closed)))
            {
                throw new ConflictException(
                    BusinessErrorCodes.CannotDeleteActiveShow,
                    "Suất diễn đã phát sinh vé đang bán, không được phép xóa.");
            }

            ev.RemoveShow(command.ShowId);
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
