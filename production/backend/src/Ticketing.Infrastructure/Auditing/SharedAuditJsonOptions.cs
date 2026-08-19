using System.Text.Json;

namespace Ticketing.Infrastructure.Auditing;

public static class SharedAuditJsonOptions
{
    public static readonly JsonSerializerOptions Default = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };
}
