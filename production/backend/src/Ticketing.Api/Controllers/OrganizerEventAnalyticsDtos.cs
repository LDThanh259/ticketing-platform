using Ticketing.Catalog.Domain.Enums;

namespace Ticketing.Api.Controllers;

public sealed record OrganizerInventoryReportDto(
    OrganizerEventHeaderDto Event,
    DateTime CapturedAtUtc,
    IReadOnlyList<OrganizerTicketInventoryDto> TicketTypes);

/// <summary>Catalog configuration plus live inventory. Runtime values are null until provisioned.</summary>
public sealed record OrganizerTicketInventoryDto(
    Guid ShowId,
    DateTime ShowStartAt,
    Guid TicketTypeId,
    string TicketTypeName,
    decimal Price,
    string Currency,
    int ConfiguredCapacity,
    bool InventoryProvisioned,
    int? SellableCapacity,
    int? InventorySold,
    int? Held,
    int? Available,
    int? Blocked,
    DateTime SaleStartAt,
    DateTime SaleEndAt,
    TicketTypeStatus Status);

public sealed record OrganizerSalesTimeseriesDto(
    OrganizerWindowDto Window,
    string Currency,
    string Bucket,
    IReadOnlyList<OrganizerSalesDayDto> Days);

public sealed record OrganizerSalesDayDto(
    DateTime DateUtc,
    int PaidOrders,
    int TicketsSold,
    long GrossRevenueMinor);

/// <summary>Dashboard order row intentionally omits the technical OrderId.</summary>
public sealed record OrganizerRecentOrderDto(
    Guid ShowId,
    DateTime? ShowStartAt,
    string Status,
    long AmountMinor,
    string Currency,
    int TicketQuantity,
    DateTime CreatedAt,
    DateTime? PaidAt,
    string? BuyerEmail,
    string? PaymentProvider);

public sealed record OrganizerRecentOrdersDto(
    IReadOnlyList<OrganizerRecentOrderDto> Orders,
    int Limit,
    bool BuyerEmailIsFull);

public sealed record OrganizerCheckInOperationsDto(
    DateTime CapturedAtUtc,
    int ConfiguredGateCount,
    int ActiveGateCount,
    int AssignedStaffCount,
    int FailedScansLast7Days,
    int DuplicateScansLast7Days,
    int ScanAttemptRetentionDays,
    IReadOnlyList<OrganizerGateCheckInDto> ByGate,
    IReadOnlyList<OrganizerCheckInHourDto> ByHourLast24Hours,
    IReadOnlyList<OrganizerStaffCheckInDto> ByStaff,
    IReadOnlyList<OrganizerCheckInOutcomeDto> ByOutcomeLast7Days);

public sealed record OrganizerGateCheckInDto(
    Guid GateId,
    string Code,
    string Name,
    bool Active,
    int CheckedInCount);

public sealed record OrganizerCheckInHourDto(DateTime HourUtc, int CheckedInCount);

public sealed record OrganizerStaffCheckInDto(string StaffLabel, int CheckedInCount);

public sealed record OrganizerCheckInOutcomeDto(string Outcome, int ScanCount);
