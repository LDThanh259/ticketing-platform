namespace Ticketing.Infrastructure.Auditing;

public sealed record AuditMetadata(
    IReadOnlyDictionary<string, object?> Values)
{
    public static AuditMetadata From(params (string Key, object? Value)[] pairs) =>
        new(pairs.ToDictionary(p => p.Key, p => p.Value));
}
