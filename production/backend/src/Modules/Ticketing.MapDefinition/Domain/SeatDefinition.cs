namespace Ticketing.MapDefinition.Domain;

/// <summary>
/// Một ghế cụ thể trong Row — sống độc lập với vòng đời của bất kỳ show nào dùng Section chứa nó.
/// SeatNumber để string vì có thể có "1A", "1B" (ghế đôi).
/// IsActive = false nghĩa là ghế bị loại bỏ vĩnh viễn (hỏng, cột che khuất...).
/// </summary>
public class SeatDefinition
{
    public Guid Id { get; set; }
    public Guid RowId { get; set; }
    public string SeatNumber { get; set; } = default!;
    public decimal? PositionX { get; set; }
    public decimal? PositionY { get; set; }
    public bool IsActive { get; set; } = true;
}
