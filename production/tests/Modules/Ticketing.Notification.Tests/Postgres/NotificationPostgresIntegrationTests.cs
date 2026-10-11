using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using System.Text.Json;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Infrastructure.Inbox;
using Ticketing.Notification.Application;
using Ticketing.Notification.Application.Services;
using Ticketing.Notification.Api.Controllers;
using Ticketing.Notification.Domain.Entities;
using Ticketing.Notification.Infrastructure.Persistence;
using Ticketing.Notification.Tests.Fakes;
using Xunit;

namespace Ticketing.Notification.Tests.Postgres;

public sealed class NotificationPostgresDatabaseFixture : IAsyncLifetime
{
    private static readonly Lazy<bool> Probe = new(CanConnect);
    private readonly string _database = $"ticketing_notification_test_{Guid.NewGuid():N}";
    private string _adminConnection = null!;
    private string _connection = null!;

    public async Task InitializeAsync()
    {
        if (!Available) return;

        var source = new NpgsqlConnectionStringBuilder(ResolveConnectionString());
        _adminConnection = new NpgsqlConnectionStringBuilder(source.ConnectionString)
        {
            Database = "postgres",
            Pooling = false
        }.ConnectionString;
        _connection = new NpgsqlConnectionStringBuilder(source.ConnectionString)
        {
            Database = _database,
            MaxPoolSize = 10
        }.ConnectionString;

        await using (var admin = new NpgsqlConnection(_adminConnection))
        {
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{_database}\"", admin);
            await create.ExecuteNonQueryAsync();
        }

        await using var db = CreateContext();
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        if (!Available) return;

        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(_adminConnection);
        await admin.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_database}\" WITH (FORCE)", admin);
        await drop.ExecuteNonQueryAsync();
    }

    public NotificationDbContext CreateContext() => new(
        new DbContextOptionsBuilder<NotificationDbContext>()
            .UseNpgsql(_connection)
            .Options);

    public bool Available => Probe.Value;

    public static string ResolveConnectionString() =>
        Environment.GetEnvironmentVariable("TEST_POSTGRES")
        ?? "Host=localhost;Port=5433;Database=postgres;Username=postgres;Password=postgres";

    private static bool CanConnect()
    {
        try
        {
            using var connection = new NpgsqlConnection(ResolveConnectionString());
            connection.Open();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static string? UnavailableReason()
    {
        if (Probe.Value) return null;

        if (string.Equals(Environment.GetEnvironmentVariable("REQUIRE_TEST_POSTGRES"), "true", StringComparison.OrdinalIgnoreCase)
            || Environment.GetEnvironmentVariable("REQUIRE_TEST_POSTGRES") == "1")
            throw new InvalidOperationException("Notification PostgreSQL integration tests are required, but PostgreSQL is unavailable.");

        return "PostgreSQL is unavailable; this is not production evidence.";
    }
}

public sealed class NotificationPostgresFactAttribute : FactAttribute
{
    public NotificationPostgresFactAttribute() => Skip = NotificationPostgresDatabaseFixture.UnavailableReason();
}

public sealed class NotificationPostgresIntegrationTests(
    NotificationPostgresDatabaseFixture fixture)
    : IClassFixture<NotificationPostgresDatabaseFixture>
{

    [NotificationPostgresFact]
    public async Task ConcurrentWorkers_OnlyOneCanClaimPendingSchedule()
    {
        var now = DateTime.UtcNow;
        var scheduled = ScheduledNotification.Create(
            Guid.NewGuid(), Guid.NewGuid(), new NotificationContent(),
            NotificationType.System, now.AddMinutes(-1));

        await using (var seed = fixture.CreateContext())
        {
            seed.ScheduledNotifications.Add(scheduled);
            await seed.SaveChangesAsync();
        }

        async Task<int> ClaimAsync()
        {
            await using var db = fixture.CreateContext();
            return await db.ScheduledNotifications
                .Where(s => s.Id == scheduled.Id && s.Status == ScheduledNotificationStatus.Pending)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(s => s.Status, ScheduledNotificationStatus.Processing)
                    .SetProperty(s => s.UpdatedAt, now));
        }

        var claims = await Task.WhenAll(Task.Run(ClaimAsync), Task.Run(ClaimAsync));

        Assert.Equal(1, claims.Sum());
        await using var verify = fixture.CreateContext();
        Assert.Equal(ScheduledNotificationStatus.Processing,
            (await verify.ScheduledNotifications.SingleAsync(s => s.Id == scheduled.Id)).Status);
    }

    [NotificationPostgresFact]
    public async Task ScheduledData_RoundTripsThroughPostgresJsonb()
    {
        var now = DateTime.UtcNow;
        var nextAttempt = now.AddMinutes(2);
        var data = new Dictionary<string, object>
        {
            [ScheduledNotification.KeyActionCode] = "booking.open",
            [ScheduledNotification.KeyPayload] = new Dictionary<string, object> { ["bookingId"] = "bk-123" },
            [ScheduledNotification.KeyRetryCount] = 1,
            [ScheduledNotification.KeyNextAttemptAt] = nextAttempt
        };
        var scheduled = ScheduledNotification.Create(
            Guid.NewGuid(), Guid.NewGuid(), new NotificationContent(),
            NotificationType.System, now.AddMinutes(-1), data: data);

        await using (var db = fixture.CreateContext())
        {
            db.ScheduledNotifications.Add(scheduled);
            await db.SaveChangesAsync();
        }

        await using var readDb = fixture.CreateContext();
        var restored = await readDb.ScheduledNotifications.SingleAsync(s => s.Id == scheduled.Id);

        Assert.Equal("booking.open", restored.Data[ScheduledNotification.KeyActionCode].ToString());
        Assert.Equal(1, restored.RetryCount);
        Assert.Equal(nextAttempt, restored.NextAttemptAtUtc());
        Assert.Contains("bookingId", restored.Data[ScheduledNotification.KeyPayload].ToString());
    }

    [NotificationPostgresFact]
    public async Task AddTemplateVersion_LocksMappedPostgresTableAndCreatesVersion()
    {
        await using var db = fixture.CreateContext();
        var template = NotificationTemplate.Create("postgres.lock.test", "Postgres lock test");
        db.NotificationTemplates.Add(template);
        await db.SaveChangesAsync();
        var controller = new TemplatesController(
            db, NullLogger<TemplatesController>.Instance);

        var result = await controller.AddVersion(template.Id, new CreateTemplateVersionRequest
        {
            PushTitle = "Title",
            PushContent = "Content",
            Language = "vi"
        }, CancellationToken.None);

        Assert.IsType<CreatedAtActionResult>(result.Result);
        Assert.Equal(1, await db.NotificationTemplateVersions.CountAsync(v => v.TemplateId == template.Id));
        Assert.Equal(1, (await db.NotificationTemplates.SingleAsync(t => t.Id == template.Id)).CurrentVersion);
    }

    [NotificationPostgresFact]
    public async Task CancelScheduledNotification_UsesPendingStatusAsAtomicClaimCondition()
    {
        await using var db = fixture.CreateContext();
        var userId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var pending = ScheduledNotification.Create(
            userId, templateId, new NotificationContent(), NotificationType.System, now.AddHours(1));
        var processing = ScheduledNotification.Create(
            userId, templateId, new NotificationContent(), NotificationType.System, now.AddHours(1));
        db.ScheduledNotifications.AddRange(pending, processing);
        await db.SaveChangesAsync();
        await db.ScheduledNotifications
            .Where(s => s.Id == processing.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(
                s => s.Status, ScheduledNotificationStatus.Processing));

        var service = NotificationServiceHarness.Create(db).Service;
        var pendingResult = await service.CancelScheduledNotificationAsync(pending.Id, userId);
        var processingResult = await service.CancelScheduledNotificationAsync(processing.Id, userId);

        Assert.Equal(ScheduledNotificationCancellationResult.Cancelled, pendingResult);
        Assert.Equal(ScheduledNotificationCancellationResult.NotPending, processingResult);
        Assert.Equal(ScheduledNotificationStatus.Cancelled,
            await db.ScheduledNotifications.Where(s => s.Id == pending.Id)
                .Select(s => s.Status).SingleAsync());
        Assert.Equal(ScheduledNotificationStatus.Processing,
            await db.ScheduledNotifications.Where(s => s.Id == processing.Id)
                .Select(s => s.Status).SingleAsync());
    }

    [NotificationPostgresFact]
    public async Task IdentityProfileOutboxEvents_UpsertAndEnableEmailDelivery()
    {
        await using var db = fixture.CreateContext();
        var userId = Guid.NewGuid();
        var consumer = new IdentityUserProfileChangedConsumer(
            db,
            new InMemoryInboxRepository(),
            NullLogger<IdentityUserProfileChangedConsumer>.Instance);

        await consumer.HandleAsync(ProfileEvent(userId, " first@example.com ", "0900000000"), CancellationToken.None);
        await consumer.HandleAsync(ProfileEvent(userId, "current@example.com", "0911111111"), CancellationToken.None);
        await consumer.HandleAsync(ProfileEvent(userId, "current@example.com", "0911111111"), CancellationToken.None);

        var template = NotificationTemplate.Create("profile.sync.test", "Profile sync test");
        template.UpdateChannelConfig(push: false, email: true, sms: false);
        db.NotificationTemplates.Add(template);
        await db.SaveChangesAsync();

        var harness = NotificationServiceHarness.Create(db, template);
        await harness.Service.CreateNotificationAsync(
            userId,
            "profile.sync.test",
            new Dictionary<string, object>(),
            NotificationType.System);

        await using var verify = fixture.CreateContext();
        var mirror = await verify.NotificationUsers.SingleAsync(u => u.Id == userId);
        Assert.Equal("current@example.com", mirror.Email);
        Assert.Equal("0911111111", mirror.PhoneNumber);
        Assert.Equal(1, await verify.NotificationUsers.CountAsync(u => u.Id == userId));
        Assert.Equal(1, harness.Email.SendCount);
    }

    private static OutboxMessage ProfileEvent(Guid userId, string email, string phone)
        => new(
            Id: Guid.NewGuid(),
            AggregateType: "identity.user",
            AggregateId: userId.ToString("D"),
            EventType: "identity.user_profile_changed",
            PayloadJson: JsonSerializer.Serialize(new { userId, email, phoneNumber = phone, username = "user" }),
            OccurredAt: DateTimeOffset.UtcNow,
            PublishedAt: null,
            Attempts: 0,
            NextAttemptAt: DateTimeOffset.UtcNow,
            LeaseUntil: null,
            LastError: null);
}
