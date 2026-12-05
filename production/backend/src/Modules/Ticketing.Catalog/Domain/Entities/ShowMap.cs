namespace Ticketing.Catalog.Domain.Entities;

/// <summary>
/// Show-owned map. The venue map is only a template used to initialize this row;
/// after creation the show map is independent and mutable only while the show is Draft.
/// </summary>
public sealed class ShowMap
{
    public Guid ShowId { get; private set; }
    public int? SourceVenueMapRevision { get; private set; }
    public int SchemaVersion { get; private set; } = 1;
    public string SnapshotJson { get; private set; } = null!;
    public int Revision { get; private set; } = 1;
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    private readonly List<ShowMapImage> _images = [];
    private readonly List<ShowMapSection> _sections = [];
    private readonly List<ShowMapSeat> _seats = [];

    public IReadOnlyList<ShowMapImage> Images => _images.AsReadOnly();
    public IReadOnlyList<ShowMapSection> Sections => _sections.AsReadOnly();
    public IReadOnlyList<ShowMapSeat> Seats => _seats.AsReadOnly();

    private ShowMap() { }

    public static ShowMap Create(
        Guid showId,
        int? sourceVenueMapRevision,
        string snapshotJson,
        DateTime? now = null,
        int revision = 0)
    {
        var utcNow = (now ?? DateTime.UtcNow).ToUniversalTime();
        return new ShowMap
        {
            ShowId = showId,
            SourceVenueMapRevision = sourceVenueMapRevision,
            SchemaVersion = 1,
            SnapshotJson = snapshotJson,
            Revision = revision,
            CreatedAt = utcNow,
            UpdatedAt = utcNow
        };
    }

    public void ReplaceContent(
        string snapshotJson,
        int? sourceVenueMapRevision,
        IEnumerable<ShowMapImage> images,
        IEnumerable<ShowMapSection> sections,
        IEnumerable<ShowMapSeat> seats,
        DateTime? now = null)
    {
        SnapshotJson = snapshotJson;
        SourceVenueMapRevision = sourceVenueMapRevision;
        Synchronize(_images, images, x => x.ImageId, (current, next) => current.UpdateFrom(next));
        Synchronize(_sections, sections, x => x.SectionId, (current, next) => current.UpdateFrom(next));
        Synchronize(_seats, seats, x => x.SeatId, (current, next) => current.UpdateFrom(next));
        Revision++;
        UpdatedAt = (now ?? DateTime.UtcNow).ToUniversalTime();
    }

    internal void RemoveSeats(IReadOnlySet<Guid> seatIds) => _seats.RemoveAll(s => seatIds.Contains(s.SeatId));

    private static void Synchronize<T>(List<T> current, IEnumerable<T> replacement,
        Func<T, Guid> key, Action<T, T> update)
    {
        var next = replacement.ToDictionary(key);
        current.RemoveAll(item => !next.ContainsKey(key(item)));
        foreach (var item in current)
        {
            update(item, next[key(item)]);
            next.Remove(key(item));
        }
        current.AddRange(next.Values);
    }

    public void IncrementRevision(DateTime? now = null)
    {
        Revision++;
        UpdatedAt = (now ?? DateTime.UtcNow).ToUniversalTime();
    }
}

public sealed class ShowMapImage
{
    public Guid ShowId { get; private set; }
    public Guid ImageId { get; private set; }
    public string ImageUrl { get; private set; } = null!;
    public int Rotation { get; private set; }
    public int DisplayOrder { get; private set; }

    private ShowMapImage() { }

    internal void UpdateFrom(ShowMapImage source)
    {
        ImageUrl = source.ImageUrl;
        Rotation = source.Rotation;
        DisplayOrder = source.DisplayOrder;
    }

    public static ShowMapImage Create(
        Guid showId, Guid imageId, string imageUrl, int rotation, int displayOrder) => new()
    {
        ShowId = showId,
        ImageId = imageId,
        ImageUrl = imageUrl,
        Rotation = rotation,
        DisplayOrder = displayOrder
    };
}

public sealed class ShowMapSection
{
    public Guid ShowId { get; private set; }
    public Guid SectionId { get; private set; }
    public string Name { get; private set; } = null!;
    public string Type { get; private set; } = null!;
    public int? GaCapacity { get; private set; }

    private ShowMapSection() { }

    internal void UpdateFrom(ShowMapSection source)
    {
        Name = source.Name;
        Type = source.Type;
        GaCapacity = source.GaCapacity;
    }

    public static ShowMapSection Create(
        Guid showId, Guid sectionId, string name, string type, int? gaCapacity) => new()
    {
        ShowId = showId,
        SectionId = sectionId,
        Name = name,
        Type = type,
        GaCapacity = type == "Ga" ? gaCapacity : null
    };
}

public sealed class ShowMapSeat
{
    public Guid ShowId { get; private set; }
    public Guid SeatId { get; private set; }
    public Guid SectionId { get; private set; }
    public string RowLabel { get; private set; } = null!;
    public string SeatNumber { get; private set; } = null!;
    public bool IsActive { get; private set; }

    private ShowMapSeat() { }

    internal void UpdateFrom(ShowMapSeat source)
    {
        SectionId = source.SectionId;
        RowLabel = source.RowLabel;
        SeatNumber = source.SeatNumber;
        IsActive = source.IsActive;
    }

    public static ShowMapSeat Create(
        Guid showId,
        Guid seatId,
        Guid sectionId,
        string rowLabel,
        string seatNumber,
        bool isActive) => new()
    {
        ShowId = showId,
        SeatId = seatId,
        SectionId = sectionId,
        RowLabel = rowLabel,
        SeatNumber = seatNumber,
        IsActive = isActive
    };
}