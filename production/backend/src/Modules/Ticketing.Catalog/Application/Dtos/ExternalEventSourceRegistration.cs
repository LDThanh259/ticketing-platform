using System.Text.Json;

namespace Ticketing.Catalog.Application.Dtos;

/// <summary>Immutable source snapshot and expected entity IDs for a resumable import.</summary>
public sealed record ExternalEventSourceRegistration(
    string Provider,
    string SourceId,
    string DatasetId,
    string PayloadSha256,
    string? SourceUrl,
    JsonElement SourcePayload,
    JsonElement ResolvedPayload,
    JsonElement EntityManifest);
