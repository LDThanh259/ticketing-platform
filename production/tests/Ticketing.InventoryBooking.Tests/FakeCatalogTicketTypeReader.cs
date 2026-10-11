using Ticketing.Core.Contracts;

namespace Ticketing.InventoryBooking.Tests;

/// <summary>
/// Fake ICatalogTicketTypeReader — test không cần Catalog DB thật.
/// Cấu hình qua dictionary.
/// </summary>
public sealed class FakeCatalogTicketTypeReader : ICatalogTicketTypeReader
{
    private readonly Dictionary<Guid, TicketTypeValidationDto> _ticketTypes;

    public FakeCatalogTicketTypeReader(IEnumerable<TicketTypeValidationDto> ticketTypes)
    {
        _ticketTypes = ticketTypes.ToDictionary(t => t.TicketTypeId);
    }

    public Task<TicketTypeValidationDto?> GetByIdAsync(
        Guid ticketTypeId, CancellationToken cancellationToken = default)
        => Task.FromResult(_ticketTypes.GetValueOrDefault(ticketTypeId));

    public Task<IReadOnlyDictionary<Guid, TicketTypeValidationDto>> GetBatchByIdsAsync(
        IReadOnlyCollection<Guid> ticketTypeIds, CancellationToken cancellationToken = default)
    {
        var result = _ticketTypes
            .Where(kv => ticketTypeIds.Contains(kv.Key))
            .ToDictionary(kv => kv.Key, kv => kv.Value);
        return Task.FromResult<IReadOnlyDictionary<Guid, TicketTypeValidationDto>>(result);
    }

    public Task<IReadOnlyList<TicketTypeValidationDto>> GetByShowAsync(
        Guid showId, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<TicketTypeValidationDto>>(
            _ticketTypes.Values.Where(t => t.ShowId == showId).ToList());
}

public sealed class FakeShowAccessibilityChecker(bool allowed = true) : IShowAccessibilityChecker
{
    public Task<bool> IsSubscribableAsync(Guid showId, CancellationToken cancellationToken = default)
        => Task.FromResult(allowed);
}
