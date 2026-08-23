namespace Ticketing.Core.Contracts;

/// <summary>
/// Đọc TicketType từ Catalog module (in-process, không JOIN trực tiếp).
/// Interface đặt ở Ticketing.Core để cả Catalog (implement) và Booking (consume)
/// cùng tham chiếu — tránh circular project reference.
/// CatalogModuleExtensions đăng ký implementation.
/// </summary>
public interface ICatalogTicketTypeReader
{
    Task<TicketTypeValidationDto?> GetByIdAsync(
        Guid ticketTypeId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<Guid, TicketTypeValidationDto>> GetBatchByIdsAsync(
        IReadOnlyCollection<Guid> ticketTypeIds,
        CancellationToken cancellationToken = default);

    /// <summary>Toàn bộ TicketType của một Show (dùng để validate đồng bộ).</summary>
    Task<IReadOnlyList<TicketTypeValidationDto>> GetByShowAsync(
        Guid showId,
        CancellationToken cancellationToken = default);
}