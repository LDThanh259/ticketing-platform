using Ticketing.Infrastructure.Auditing;
using Xunit;

public class AuditWriterTests
{
    private sealed class TestAuditWriter : PostgresAuditLogWriterBase
    {
        protected override string TableName => "test_audit_logs";

        public (string Sql, System.Data.Common.DbParameter[] Parameters) GetMapping(AuditLogEntry entry)
        {
            var result = MapEntry(entry);
            return (result.Sql, result.Parameters);
        }
    }

    [Fact]
    public void DefaultMapEntry_MapsAllStandardColumns_WithJsonMetadata()
    {
        var writer = new TestAuditWriter();
        var entry = new AuditLogEntry(
            Id: Guid.NewGuid(),
            ActorUserId: Guid.NewGuid(),
            Action: "user.ban",
            TargetType: "user",
            TargetId: Guid.NewGuid().ToString("N"),
            Metadata: AuditMetadata.From(("reason", "abuse"), ("durationMinutes", 60)),
            IpAddress: "127.0.0.1",
            UserAgent: "UnitTests",
            CreatedAt: DateTimeOffset.UtcNow);

        var (sql, parameters) = writer.GetMapping(entry);

        Assert.Contains("INSERT INTO test_audit_logs", sql);
        Assert.Equal(9, parameters.Length);

        var metadataParam = parameters.First(p => p.ParameterName == "@metadata_json");
        Assert.NotNull(metadataParam.Value);
        var jsonStr = metadataParam.Value.ToString();
        Assert.Contains("\"reason\":\"abuse\"", jsonStr);
        Assert.Contains("\"durationMinutes\":60", jsonStr);
    }

    [Fact]
    public async Task InMemoryAuditLogWriter_StoresEntriesInOrder()
    {
        var writer = new InMemoryAuditLogWriter();
        var entry1 = new AuditLogEntry(
            Guid.NewGuid(), null, "user.login", null, null, null, null, null, DateTimeOffset.UtcNow);
        var entry2 = new AuditLogEntry(
            Guid.NewGuid(), null, "user.logout", null, null, null, null, null, DateTimeOffset.UtcNow);

        await writer.WriteAsync(entry1);
        await writer.WriteAsync(entry2);

        Assert.Equal(2, writer.Entries.Count);
        Assert.Equal("user.login", writer.Entries.First().Action);
        Assert.Equal("user.logout", writer.Entries.Last().Action);
    }
}
