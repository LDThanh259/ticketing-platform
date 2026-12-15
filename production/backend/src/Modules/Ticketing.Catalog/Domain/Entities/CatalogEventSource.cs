using System.Text.Json;

namespace Ticketing.Catalog.Domain.Entities;

/// <summary>
/// Provenance and resumable import checkpoint for an event from an external catalog.
/// Complete means the Catalog event graph matches EntityManifest. It does not imply
/// that the event is published or its inventory is provisioned.
/// </summary>
public sealed class CatalogEventSource
{
    private CatalogEventSource() { }

    public string Provider { get; private set; } = null!;
    public string SourceId { get; private set; } = null!;
    public Guid EventId { get; private set; }
    public Guid OrganizationId { get; private set; }
    public string DatasetId { get; private set; } = null!;
    public string PayloadSha256 { get; private set; } = null!;
    public string? SourceUrl { get; private set; }
    public string SourcePayloadJson { get; private set; } = null!;
    public string ResolvedPayloadJson { get; private set; } = null!;
    public string EntityManifestJson { get; private set; } = null!;
    public string Status { get; private set; } = null!;
    public DateTime ImportedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }
    public DateTime? CompletedAt { get; private set; }
    public Guid? ImportedBy { get; private set; }
    public Event Event { get; private set; } = null!;

    public static CatalogEventSource Create(
        string provider,
        string sourceId,
        Guid eventId,
        Guid organizationId,
        string datasetId,
        string payloadSha256,
        string? sourceUrl,
        JsonElement sourcePayload,
        JsonElement resolvedPayload,
        JsonElement entityManifest,
        Guid importedBy,
        DateTime? now = null)
    {
        var timestamp = (now ?? DateTime.UtcNow).ToUniversalTime();
        return new CatalogEventSource
        {
            Provider = provider,
            SourceId = sourceId,
            EventId = eventId,
            OrganizationId = organizationId,
            DatasetId = datasetId,
            PayloadSha256 = payloadSha256,
            SourceUrl = sourceUrl,
            SourcePayloadJson = sourcePayload.GetRawText(),
            ResolvedPayloadJson = resolvedPayload.GetRawText(),
            EntityManifestJson = entityManifest.GetRawText(),
            Status = "partial",
            ImportedAt = timestamp,
            UpdatedAt = timestamp,
            ImportedBy = importedBy
        };
    }

    public bool Matches(CatalogEventSource candidate) =>
        EventId == candidate.EventId
        && OrganizationId == candidate.OrganizationId
        && SourceUrl == candidate.SourceUrl
        && ImportedBy == candidate.ImportedBy
        && string.Equals(Provider, candidate.Provider, StringComparison.Ordinal)
        && string.Equals(SourceId, candidate.SourceId, StringComparison.Ordinal)
        && string.Equals(DatasetId, candidate.DatasetId, StringComparison.Ordinal)
        && string.Equals(PayloadSha256, candidate.PayloadSha256, StringComparison.Ordinal)
        && JsonEquivalent(SourcePayloadJson, candidate.SourcePayloadJson)
        && JsonEquivalent(ResolvedPayloadJson, candidate.ResolvedPayloadJson)
        && JsonEquivalent(EntityManifestJson, candidate.EntityManifestJson);

    public void MarkComplete(DateTime? now = null)
    {
        if (Status == "complete")
            return;

        Status = "complete";
        CompletedAt = (now ?? DateTime.UtcNow).ToUniversalTime();
        UpdatedAt = CompletedAt.Value;
    }

    private static bool JsonEquivalent(string left, string right)
    {
        using var leftDocument = JsonDocument.Parse(left);
        using var rightDocument = JsonDocument.Parse(right);
        return JsonElement.DeepEquals(leftDocument.RootElement, rightDocument.RootElement);
    }
}
