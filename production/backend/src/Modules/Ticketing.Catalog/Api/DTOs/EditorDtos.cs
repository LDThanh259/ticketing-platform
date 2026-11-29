using System.Text.Json.Serialization;
using Ticketing.Catalog.Application.Dtos;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Core.Contracts.MapDefinition;

namespace Ticketing.Catalog.Api.DTOs;

public sealed record EventEditorDto(
    Guid EventId,
    string EventTitle,
    string EventStatus,
    Guid? VenueId,
    string? VenueName,
    VenueMapDto? VenueTemplateMap,
    IReadOnlyList<ShowEditorDto> Shows,
    ServerDraftDto? ServerDraft);

public sealed record ShowEditorDto(
    Guid ShowId,
    DateTime StartAt,
    DateTime EndAt,
    ShowStatus Status,
    Guid? MapVersionId,
    int ConfigRevision,
    VenueMapDto? ShowMap,
    int? ShowMapRevision,
    IReadOnlyList<TicketTypeDto> TicketTypes);

public sealed record ServerDraftDto(
    int Revision,
    int SchemaVersion,
    DateTime UpdatedAt,
    Guid UpdatedBy,
    string DraftJson);

public sealed record SaveEventDraftRequest(
    [property: JsonPropertyName("expectedRevision")] int ExpectedRevision,
    [property: JsonPropertyName("schemaVersion")] int SchemaVersion,
    [property: JsonPropertyName("draftJson")] string DraftJson);

public sealed record SaveEventDraftResponse(
    int Revision,
    DateTime UpdatedAt);

public sealed record SaveShowConfigurationRequest(
    [property: JsonPropertyName("expectedShowRevision")] int ExpectedShowRevision,
    [property: JsonPropertyName("idempotencyKey")] Guid? IdempotencyKey,
    [property: JsonPropertyName("mapSnapshot")] VenueMapDto? MapSnapshot,
    [property: JsonPropertyName("ticketAssignments")] IReadOnlyList<TicketAssignmentRequest> TicketAssignments);

public sealed record TicketAssignmentRequest(
    [property: JsonPropertyName("ticketTypeId")] Guid TicketTypeId,
    [property: JsonPropertyName("salesMode")] TicketSalesMode SalesMode,
    [property: JsonPropertyName("sectionId")] Guid? SectionId,
    [property: JsonPropertyName("overrideCapacity")] int? OverrideCapacity);

public sealed record SaveShowConfigurationResponse(
    Guid ShowId,
    int? ShowMapRevision,
    int ConfigRevision,
    DateTime UpdatedAt,
    IReadOnlyList<TicketConfigurationResultDto> Tickets)
{
    public Guid? MapVersionId => null;
}

public sealed record TicketConfigurationResultDto(
    Guid TicketTypeId,
    TicketSalesMode SalesMode,
    Guid? SeatMapSectionId,
    int Capacity,
    int AllocatedSeatsCount,
    int Revision);

public sealed record UpdateShowScheduleRequest(
    [property: JsonPropertyName("startAt")] DateTime StartAt,
    [property: JsonPropertyName("endAt")] DateTime EndAt);

public sealed record ShowPreviewDto(
    Guid ShowId,
    DateTime StartAt,
    DateTime EndAt,
    ShowStatus Status,
    Guid? MapVersionId,
    int ConfigRevision,
    VenueMapDto? Map,
    int? ShowMapRevision,
    IReadOnlyList<TicketPreviewDto> Tickets,
    bool IsReadyForSale,
    IReadOnlyList<string> ValidationIssues);

public sealed record TicketPreviewDto(
    Guid Id,
    string Name,
    decimal Price,
    string Currency,
    int Capacity,
    int? PlannedCapacity,
    TicketSalesMode SalesMode,
    Guid? SeatMapSectionId,
    string? SectionName,
    TicketTypeStatus Status);
