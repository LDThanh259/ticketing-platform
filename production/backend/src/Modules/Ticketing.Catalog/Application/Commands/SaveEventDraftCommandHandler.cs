using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Ticketing.Catalog.Api.DTOs;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;

namespace Ticketing.Catalog.Application.Commands;

public sealed record SaveEventDraftCommand(
    Guid EventId,
    int ExpectedRevision,
    int SchemaVersion,
    string DraftJson,
    Guid ActorId,
    Guid OrganizationId);

public sealed class SaveEventDraftCommandHandler(CatalogDbContext db)
{
    public async Task<SaveEventDraftResponse> HandleAsync(SaveEventDraftCommand command, CancellationToken ct = default)
    {
        if (command.OrganizationId == Guid.Empty)
            throw new ForbiddenException(BusinessErrorCodes.Forbidden, "Organization context is required.");

        var ev = await db.Events
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == command.EventId, ct)
            ?? throw new NotFoundException(BusinessErrorCodes.EventNotFound, $"Event {command.EventId} not found.");

        if (ev.OrganizerId != command.ActorId || ev.OrganizationId != command.OrganizationId)
            throw new ForbiddenException(BusinessErrorCodes.EventNotOwned, "Organizer does not own this event.");

        if (string.IsNullOrWhiteSpace(command.DraftJson))
            throw new ValidationException(BusinessErrorCodes.ValidationError, "DraftJson cannot be empty.");

        if (Encoding.UTF8.GetByteCount(command.DraftJson) > EventDraft.MaxDraftBytes)
        {
            throw new ValidationException(
                BusinessErrorCodes.DraftSizeExceeded,
                $"Dữ liệu bản nháp vượt quá giới hạn {EventDraft.MaxDraftBytes / (1024 * 1024)} MB.");
        }

        if (command.SchemaVersion != 1)
        {
            throw new ValidationException(
                BusinessErrorCodes.InvalidSchemaVersion,
                $"Phiên bản schema {command.SchemaVersion} không được hỗ trợ (chỉ hỗ trợ phiên bản 1).");
        }

        try
        {
            using var doc = JsonDocument.Parse(command.DraftJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new ValidationException(
                    BusinessErrorCodes.ValidationError,
                    "Dữ liệu bản nháp phải là một đối tượng JSON (Object).");
            }
        }
        catch (JsonException ex)
        {
            throw new ValidationException(
                BusinessErrorCodes.ValidationError,
                $"Cú pháp JSON của bản nháp không hợp lệ: {ex.Message}");
        }

        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(ct)
            : null;
        try
        {
            if (db.Database.IsRelational())
            {
                await db.Events
                    .FromSqlInterpolated($"SELECT * FROM events WHERE \"Id\" = {command.EventId} FOR UPDATE")
                    .SingleOrDefaultAsync(ct);
            }

            var current = await db.Events.AsNoTracking().SingleAsync(e => e.Id == command.EventId, ct);
            if (current.OrganizerId != command.ActorId || current.OrganizationId != command.OrganizationId)
                throw new ForbiddenException(BusinessErrorCodes.EventNotOwned, "Organizer does not own this event.");
            if (current.Status != Domain.Enums.EventStatus.Draft)
                throw new ConflictException(BusinessErrorCodes.EventNotEditable, "Chỉ lưu bản nháp khi sự kiện còn Nháp.");

            var draft = await db.EventDrafts.FirstOrDefaultAsync(d => d.EventId == command.EventId, ct);
            if (draft is null)
            {
                if (command.ExpectedRevision != 0)
                    throw new ConflictException(BusinessErrorCodes.DraftConcurrentModification, "Bản nháp chưa tồn tại; tải lại revision trước khi lưu.");
                var venueId = ev.VenueId ?? Guid.Empty;
                draft = EventDraft.Create(
                    command.EventId,
                    venueId,
                    command.DraftJson,
                    command.ActorId,
                    command.SchemaVersion);
                db.EventDrafts.Add(draft);
            }
            else
            {
                if (draft.Revision != command.ExpectedRevision)
                {
                    throw new ConflictException(
                        BusinessErrorCodes.DraftConcurrentModification,
                        $"Bản nháp đã bị cập nhật bởi người khác (hiện tại: rev {draft.Revision}, kỳ vọng: rev {command.ExpectedRevision}).");
                }

                draft.Update(
                    command.DraftJson,
                    command.ActorId,
                    command.ExpectedRevision,
                    command.SchemaVersion);
            }

            await db.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);

            return new SaveEventDraftResponse(draft.Revision, draft.UpdatedAt);
        }
        catch
        {
            if (tx is not null) await tx.RollbackAsync(ct);
            throw;
        }
    }
}
