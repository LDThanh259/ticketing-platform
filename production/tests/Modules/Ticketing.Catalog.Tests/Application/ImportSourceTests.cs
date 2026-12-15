using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Catalog.Application.Commands;
using Ticketing.Catalog.Application.Dtos;
using Ticketing.Catalog.Domain.Enums;
using Ticketing.Catalog.Infrastructure.Persistence;
using Ticketing.Catalog.Tests.Fakes;
using Ticketing.Core.Exceptions;
using Xunit;

namespace Ticketing.Catalog.Tests.Application;

public sealed class ImportSourceTests : IDisposable
{
    private readonly CatalogDbContext db = new(new DbContextOptionsBuilder<CatalogDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly StubMediaReader media = new();
    private readonly Guid actor = Guid.NewGuid(), org = Guid.NewGuid(), show = Guid.NewGuid(), ticket = Guid.NewGuid();
    private readonly CreateEventCommandHandler handler;
    private readonly ImportSourcesService imports;
    private readonly CreateEventCommand command;

    public ImportSourceTests()
    {
        var repository = new CatalogRepository(db);
        handler = new(repository, media, NullLogger<CreateEventCommandHandler>.Instance);
        imports = new(repository, media);
        var start = DateTime.UtcNow.AddDays(20);
        command = new("Demo", null, [], EventMode.Online, null, media.AddReadyBanner(), null,
            null, null, null, null, null, null, null, null, null, null, null, null,
            actor, start, start.AddHours(2), OrganizationId: org, ClientId: Guid.NewGuid());
        command = WithSource(command.ClientId!.Value);
    }

    private CreateEventCommand WithSource(Guid id)
    {
        var raw = JsonSerializer.SerializeToElement(new { sourceId = 123 });
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw.GetRawText())));
        var schedule = new[] { new { id = show, sourceKey = "123:s", tickets = new[] { new { id = ticket, sourceKey = "123:s:t" } } } };
        return command with { ClientId = id, ExternalSource = new ExternalEventSourceRegistration(
            "ticketbox.vn", "123", "demo", hash, null, raw,
            JsonSerializer.SerializeToElement(new { clientId = id, sourceId = "123" }),
            JsonSerializer.SerializeToElement(new { eventId = id, shows = schedule })) };
    }

    [Fact]
    public async Task ReplayAndScope()
    {
        var created = await handler.HandleAsync(command);
        db.ChangeTracker.Clear();
        Assert.Equal(created.Id, (await handler.HandleAsync(command)).Id);
        Assert.Equal("partial", (await imports.GetAsync("ticketbox.vn", "123", org, actor))!.Status);
        Assert.Null(await imports.GetAsync("ticketbox.vn", "123", org, Guid.NewGuid()));
        Assert.Null(await imports.GetAsync("ticketbox.vn", "123", Guid.NewGuid(), actor));
        Assert.Equal(["123"], await imports.LookupAsync(["123", "234"]));
        await Assert.ThrowsAsync<ConflictException>(() => handler.HandleAsync(WithSource(Guid.NewGuid())));
        await Assert.ThrowsAsync<ConflictException>(() => handler.HandleAsync(command with {
            ExternalSource = command.ExternalSource! with { DatasetId = "changed" } }));
        Assert.Single(db.Events);
    }

    [Fact]
    public async Task WrongHashDoesNotCreateDraft()
    {
        await Assert.ThrowsAsync<ValidationException>(() => handler.HandleAsync(command with {
            ExternalSource = command.ExternalSource! with { PayloadSha256 = new string('0', 64) } }));
        Assert.Empty(db.Events);
    }

    [Fact]
    public async Task CompleteOnlyAfterManifestAndMediaMatch()
    {
        var ev = await handler.HandleAsync(command);
        Task<ImportSourceState> Complete() => imports.CompleteAsync("ticketbox.vn", "123", ev.Id, org, actor);
        await Assert.ThrowsAsync<ConflictException>(Complete);
        var current = await db.Events.SingleAsync();
        var slot = current.AddShow(ev.StartAt, ev.EndAt, id: show);
        slot.AddTicketType(null, "GA", 12, 40, 1, 5, null, null, ev.StartAt.AddDays(-1), ev.StartAt, id: ticket);
        await db.SaveChangesAsync();
        media.ReadyAssets.Clear();
        await Assert.ThrowsAsync<ConflictException>(Complete);
        media.ReadyAssets.Add(ev.BannerMediaId!.Value);
        var result = await Complete();
        Assert.Equal("complete", result.Status);
        Assert.False(result.InventoryVerified);
        Assert.Equal(result.CompletedAt, (await Complete()).CompletedAt);
        Assert.Equal(EventStatus.Draft, (await db.Events.SingleAsync()).Status);
    }

    public void Dispose() => db.Dispose();
}
