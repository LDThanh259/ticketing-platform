using System.Text.Json;

namespace Ticketing.Catalog.Application.Dtos;

public sealed record ImportSourceState(
    string Provider,
    string SourceId,
    string DatasetId,
    string PayloadSha256,
    string? SourceUrl,
    Guid EventId,
    Guid OrganizationId,
    string Status,
    DateTime ImportedAt,
    DateTime UpdatedAt,
    DateTime? CompletedAt,
    JsonElement SourcePayload,
    JsonElement ResolvedPayload,
    JsonElement EntityManifest,
    object ActualEntityManifest,
    string InventoryStatus,
    bool InventoryVerified);
