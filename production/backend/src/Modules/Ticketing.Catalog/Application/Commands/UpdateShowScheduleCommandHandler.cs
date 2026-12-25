using Ticketing.Core.Contracts.EventAccess;
using Microsoft.EntityFrameworkCore;
using Ticketing.Catalog.Application;
using Ticketing.Catalog.Application.Dtos;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Money;
using Ticketing.Core.Resources;

namespace Ticketing.Catalog.Application.Commands;

public sealed record UpdateShowScheduleCommand(
    Guid ShowId,
    DateTime StartAt,
    DateTime EndAt,
    Guid ActorId,
    Guid OrganizationId);

public sealed class UpdateShowScheduleCommandHandler(CatalogDbContext db, EventScope? scope = null)
{
    private readonly EventScope _scope = scope ?? EventScope.Legacy(new CatalogRepository(db));

    public async Task<ShowDto> HandleAsync(UpdateShowScheduleCommand command, CancellationToken ct = default)
    {
        if (command.OrganizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");

        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(ct)
            : null;
        try
        {
            var eventId = await db.Events
                .Where(e => e.Shows.Any(s => s.Id == command.ShowId))
                .Select(e => e.Id)
                .FirstOrDefaultAsync(ct);

            if (eventId == Guid.Empty)
                throw new NotFoundException(BusinessErrorCodes.ShowNotFound, $"Show {command.ShowId} not found.");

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
                ?? throw new NotFoundException(BusinessErrorCodes.ShowNotFound, $"Show {command.ShowId} not found.");

            await _scope.EnsureAsync(ev, command.ActorId, command.OrganizationId, EventPermissions.ShowsManage, ct);

            // Chỉ cho phép sửa thời gian suất diễn khi sự kiện còn ở trạng thái nháp (Draft)
            if (ev.Status != EventStatus.Draft)
            {
                throw new ConflictException(
                    BusinessErrorCodes.EventNotEditable,
                    "Chỉ có thể thay đổi thời gian suất diễn khi sự kiện còn ở trạng thái nháp (Draft).");
            }

            var show = ev.Shows.First(s => s.Id == command.ShowId);

            if (show.Status != ShowStatus.Scheduled)
            {
                throw new ConflictException(
                    BusinessErrorCodes.ShowNotEditable,
                    $"Không thể sửa thời gian suất diễn ở trạng thái {show.Status}.");
            }

            if (command.EndAt <= command.StartAt)
            {
                throw new ValidationException(
                    BusinessErrorCodes.ValidationError,
                    "Thời gian kết thúc phải sau thời gian bắt đầu.");
            }

            if (command.StartAt < ev.StartAt || command.EndAt > ev.EndAt)
            {
                throw new ValidationException(
                    BusinessErrorCodes.InvalidShowTimeWindow,
                    "Thời gian suất diễn nằm ngoài khung thời gian sự kiện.");
            }

            show.UpdateSchedule(command.StartAt, command.EndAt, ev.StartAt, ev.EndAt);
            await db.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);

            var currency = ev.Currency ?? CurrencyCatalog.LegacyDefaultCode;
            return show.ToDto(currency);
        }
        catch
        {
            if (tx is not null) await tx.RollbackAsync(ct);
            throw;
        }
    }
}
