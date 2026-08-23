namespace Ticketing.MapDefinition.Domain;

/// <summary>
/// Một hàng ghế trong Section — chỉ có ý nghĩa khi Section.Type = Seated.
/// </summary>
public class Row
{
    public Guid Id { get; set; }
    public Guid SectionId { get; set; }
    public string RowLabel { get; set; } = default!;
    public int DisplayOrder { get; set; }

    public ICollection<SeatDefinition> Seats { get; set; } = new List<SeatDefinition>();
}
