using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ticketing.Catalog.Application.Dtos;
using Ticketing.Core.Exceptions;
using Ticketing.Core.Resources;

namespace Ticketing.Catalog.Application.Commands;

internal static partial class ExternalSourceRegistrationValidator
{
    private const int MaxSourcePayloadBytes = 2 * 1024 * 1024;
    private const int MaxResolvedPayloadBytes = 2 * 1024 * 1024;
    private const int MaxManifestBytes = 512 * 1024;
    private const int MaxTotalBytes = 5 * 1024 * 1024;

    public static bool ValidId(string? id) => id is not null && SourceIdPattern().IsMatch(id);

    public static void Validate(ExternalEventSourceRegistration source, Guid expectedEventId)
    {
        var provider = source.Provider.Trim().ToLowerInvariant();
        var sourceId = source.SourceId.Trim();
        if (provider != "ticketbox.vn" || sourceId.Length is 0 or > 200 || !SourceIdPattern().IsMatch(sourceId))
            throw Invalid("Unsupported or invalid external source identity.");
        if (string.IsNullOrWhiteSpace(source.DatasetId) || source.DatasetId.Length > 100)
            throw Invalid("Dataset ID is required and must be at most 100 characters.");
        if (!Sha256Pattern().IsMatch(source.PayloadSha256))
            throw Invalid("Payload hash must be a SHA-256 hex digest.");
        if (source.SourceUrl is { Length: > 2048 })
            throw Invalid("Source URL exceeds the length limit.");
        if (source.SourceUrl is { } url
            && (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
                || uri.Scheme != Uri.UriSchemeHttps
                || uri.Host is not ("ticketbox.vn" or "www.ticketbox.vn")))
            throw Invalid("Source URL must be an HTTPS Ticketbox URL.");

        if (source.SourcePayload.ValueKind != JsonValueKind.Object ||
            !source.SourcePayload.TryGetProperty("sourceId", out var rawId) || rawId.ToString() != sourceId ||
            source.ResolvedPayload.ValueKind != JsonValueKind.Object ||
            !source.ResolvedPayload.TryGetProperty("sourceId", out var resolvedId) || resolvedId.ToString() != sourceId ||
            !TryReadGuid(source.ResolvedPayload, "clientId", out var clientId) || clientId != expectedEventId ||
            source.EntityManifest.ValueKind != JsonValueKind.Object)
            throw Invalid("Source identity differs from the resolved event.");

        var sourceBytes = Encoding.UTF8.GetByteCount(source.SourcePayload.GetRawText());
        var resolvedBytes = Encoding.UTF8.GetByteCount(source.ResolvedPayload.GetRawText());
        var manifestBytes = Encoding.UTF8.GetByteCount(source.EntityManifest.GetRawText());
        if (sourceBytes > MaxSourcePayloadBytes || resolvedBytes > MaxResolvedPayloadBytes
            || manifestBytes > MaxManifestBytes || sourceBytes + resolvedBytes + manifestBytes > MaxTotalBytes)
            throw Invalid("External source metadata exceeds the request size limit.");
        if (source.SourcePayload.ValueKind != JsonValueKind.Object
            || source.ResolvedPayload.ValueKind != JsonValueKind.Object
            || source.EntityManifest.ValueKind != JsonValueKind.Object)
            throw Invalid("Source payload, resolved payload, and entity manifest must be JSON objects.");

        var actualHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source.SourcePayload.GetRawText())))
            .ToLowerInvariant();
        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(actualHash), Encoding.ASCII.GetBytes(source.PayloadSha256.ToLowerInvariant())))
            throw Invalid("Payload hash does not match the submitted source payload.");

        var manifest = source.EntityManifest;
        if (!TryReadGuid(manifest, "eventId", out var eventId) || eventId != expectedEventId
            || !manifest.TryGetProperty("shows", out var shows)
            || shows.ValueKind != JsonValueKind.Array || shows.GetArrayLength() == 0)
            throw Invalid("Entity manifest must include the matching event ID and at least one show.");

        var keys = new HashSet<string>();
        var showIds = new HashSet<Guid> { expectedEventId };

        foreach (var show in shows.EnumerateArray())
        {
            if (show.ValueKind != JsonValueKind.Object
                || !TryReadGuid(show, "id", out var showId) || !showIds.Add(showId)
                || !HasSourceKey(show) || !keys.Add(show.GetProperty("sourceKey").GetString()!)
                || !show.TryGetProperty("tickets", out var tickets)
                || tickets.ValueKind != JsonValueKind.Array || tickets.GetArrayLength() == 0)
                throw Invalid("Entity manifest contains an invalid or duplicate show.");

            foreach (var ticket in tickets.EnumerateArray())
            {
                if (ticket.ValueKind != JsonValueKind.Object
                    || !TryReadGuid(ticket, "id", out var ticketId) || !showIds.Add(ticketId)
                    || !HasSourceKey(ticket) || !keys.Add(ticket.GetProperty("sourceKey").GetString()!))
                    throw Invalid("Entity manifest contains an invalid or duplicate ticket.");
            }
        }
    }

    private static bool HasSourceKey(JsonElement element)
        => element.TryGetProperty("sourceKey", out var key)
            && key.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(key.GetString())
            && key.GetString()!.Length <= 500;

    private static bool TryReadGuid(JsonElement parent, string propertyName, out Guid value)
    {
        value = default;
        return parent.TryGetProperty(propertyName, out var element)
            && element.ValueKind == JsonValueKind.String
            && Guid.TryParse(element.GetString(), out value)
            && value != Guid.Empty;
    }

    private static ValidationException Invalid(string message)
        => new ValidationException(BusinessErrorCodes.ValidationError, message);

    [GeneratedRegex("^[1-9][0-9]{0,19}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex SourceIdPattern();

    [GeneratedRegex("^[A-Fa-f0-9]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex Sha256Pattern();
}
