using System.Text;

namespace Ticketing.Catalog.Domain.Entities;

/// <summary>
/// Bản nháp sơ đồ và liên kết của sự kiện được lưu trữ trên server.
/// Cho phép lưu lại tiến độ công việc dở dang trong Map Editor trước khi commit cấu hình suất.
/// </summary>
public sealed class EventDraft
{
    public const int MaxDraftBytes = 5 * 1024 * 1024; // 5 MB

    private EventDraft() { }

    public Guid EventId { get; private set; }
    public Guid VenueId { get; private set; }
    public int Revision { get; private set; } = 1;
    public int SchemaVersion { get; private set; } = 1;
    public string DraftJson { get; private set; } = null!;
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }
    public Guid UpdatedBy { get; private set; }

    public static EventDraft Create(
        Guid eventId,
        Guid venueId,
        string draftJson,
        Guid updatedBy,
        int schemaVersion = 1,
        DateTime? now = null)
    {
        if (eventId == Guid.Empty)
            throw new ArgumentException("EventId is required.", nameof(eventId));
        if (venueId == Guid.Empty)
            throw new ArgumentException("VenueId is required.", nameof(venueId));
        if (updatedBy == Guid.Empty)
            throw new ArgumentException("UpdatedBy is required.", nameof(updatedBy));
        ValidateDraftJson(draftJson);

        var utcNow = (now ?? DateTime.UtcNow).ToUniversalTime();
        return new EventDraft
        {
            EventId = eventId,
            VenueId = venueId,
            Revision = 1,
            SchemaVersion = schemaVersion > 0 ? schemaVersion : 1,
            DraftJson = draftJson,
            CreatedAt = utcNow,
            UpdatedAt = utcNow,
            UpdatedBy = updatedBy
        };
    }

    public void Update(
        string draftJson,
        Guid updatedBy,
        int expectedRevision,
        int schemaVersion = 1,
        DateTime? now = null)
    {
        if (updatedBy == Guid.Empty)
            throw new ArgumentException("UpdatedBy is required.", nameof(updatedBy));
        if (Revision != expectedRevision)
            throw new InvalidOperationException($"Draft revision conflict. Expected {expectedRevision}, but current is {Revision}.");
        ValidateDraftJson(draftJson);

        var utcNow = (now ?? DateTime.UtcNow).ToUniversalTime();
        DraftJson = draftJson;
        SchemaVersion = schemaVersion > 0 ? schemaVersion : 1;
        UpdatedBy = updatedBy;
        UpdatedAt = utcNow;
        Revision++;
    }

    public static void ValidateDraftJson(string draftJson)
    {
        if (string.IsNullOrWhiteSpace(draftJson))
            throw new ArgumentException("DraftJson cannot be empty.", nameof(draftJson));
        if (Encoding.UTF8.GetByteCount(draftJson) > MaxDraftBytes)
            throw new ArgumentOutOfRangeException(nameof(draftJson),
                $"DraftJson vượt giới hạn {MaxDraftBytes / (1024 * 1024)} MB.");
    }
}
