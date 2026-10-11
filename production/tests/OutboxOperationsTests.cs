using System.Security.Claims;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Api;
using Ticketing.Api.Controllers;
using Ticketing.Infrastructure.Outbox;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class OutboxOperationsTests
{
    [Fact]
    public async Task Replay_ResetsQuarantineAndRecordsActorAndReason()
    {
        var repository = new InMemoryOutboxRepository();
        await repository.WriteAsync("test", "order-1", "payment.confirmed", new { orderId = "order-1" });
        var message = Assert.Single(await repository.ClaimPendingAsync(1));
        await repository.QuarantineAsync(message.Id, message.Attempts, "broken payload");
        var controller = CreateController(repository, "admin-42");

        var result = await controller.ReplayQuarantined(
            message.Id,
            new OutboxQuarantineActionRequest { Reason = "Verified provider event" },
            CancellationToken.None);

        Assert.IsType<AcceptedResult>(result);
        Assert.Equal(0, await repository.GetQuarantinedCountAsync());
        var action = Assert.Single(await repository.ListAdminActionsAsync(message.Id));
        Assert.Equal("replay", action.Action);
        Assert.Equal("admin-42", action.Actor);
        Assert.Equal("Verified provider event", action.Reason);
        var replayed = Assert.Single(await repository.ClaimPendingAsync(1));
        Assert.Equal(message.Id, replayed.Id);
        Assert.Equal(1, replayed.Attempts);
    }

    [Fact]
    public async Task Dismiss_RemovesMessageFromQuarantineAndRecordsAudit()
    {
        var repository = new InMemoryOutboxRepository();
        await repository.WriteAsync("test", "order-2", "payment.confirmed", new { orderId = "order-2" });
        var message = Assert.Single(await repository.ClaimPendingAsync(1));
        await repository.QuarantineAsync(message.Id, message.Attempts, "legacy test data");
        var controller = CreateController(repository, "on-call");

        var result = await controller.DismissQuarantined(
            message.Id,
            new OutboxQuarantineActionRequest { Reason = "Confirmed as non-production test data" },
            CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);
        Assert.Equal(0, await repository.GetQuarantinedCountAsync());
        Assert.Empty(await repository.ListQuarantinedAsync(10, 0));
        var action = Assert.Single(await repository.ListAdminActionsAsync(message.Id));
        Assert.Equal("dismiss", action.Action);
        Assert.Equal("on-call", action.Actor);
    }

    [Fact]
    public async Task QuarantineMetrics_SeparateMoneyFromPaymentNotification()
    {
        var repository = new InMemoryOutboxRepository();
        await repository.WriteAsync("payment", "capture", "payment.confirmed", new { });
        await repository.WriteAsync("payment", "late", "payment.late_success_refund_pending", new { });
        foreach (var message in await repository.ClaimPendingAsync(2))
            await repository.QuarantineAsync(message.Id, message.Attempts, "test");

        var counts = await repository.GetQuarantinedCountsByGroupAsync();

        Assert.Equal(1, counts["money"]);
        Assert.Equal(1, counts["notification"]);
        Assert.Equal(0, counts["other"]);
    }

    [Fact]
    public void ProductionStartupFailsWhenAnEmittedEventHasNoConsumer()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            OutboxConsumerRegistrationValidator.Validate(
                ["payment.confirmed", "media.ready"],
                ["payment.confirmed"],
                isDevelopment: false,
                NullLogger.Instance));

        Assert.Contains("media.ready", exception.Message);
    }

    [Fact]
    public void DevelopmentStartupReportsMissingConsumerWithoutFailing()
    {
        var missing = OutboxConsumerRegistrationValidator.Validate(
            ["payment.confirmed"],
            [],
            isDevelopment: true,
            NullLogger.Instance);

        Assert.Equal(new[] { "payment.confirmed" }, missing);
    }

    [Fact]
    public async Task Readiness_ExcludesOutboxDiagnosticCheckFromRoutingDecision()
    {
        var checks = new RecordingHealthCheckService();
        var controller = new HealthController(checks, new ConfigurationBuilder().Build())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        var result = await controller.Ready(CancellationToken.None);

        Assert.IsType<OkObjectResult>(result);
        Assert.True(checks.WasSelected("postgres-config-ready"));
        Assert.False(checks.WasSelected("outbox-worker-ready"));
    }

    private static OutboxController CreateController(IOutboxRepository repository, string actor)
    {
        var controller = new OutboxController(
            repository,
            new ConfigurationBuilder().Build(),
            null,
            NullLogger<OutboxController>.Instance,
            null)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                        [new Claim("sub", actor)], "test"))
                }
            }
        };
        return controller;
    }

    private sealed class RecordingHealthCheckService : HealthCheckService
    {
        private readonly HashSet<string> _selected = new(StringComparer.Ordinal);

        public override Task<HealthReport> CheckHealthAsync(
            Func<HealthCheckRegistration, bool>? predicate,
            CancellationToken cancellationToken = default)
        {
            if (predicate is null) return Task.FromResult(Report(HealthStatus.Unhealthy));
            var readiness = Registration("postgres-config-ready", "readiness");
            var outbox = Registration("outbox-worker-ready", "diagnostic");
            if (predicate(readiness)) _selected.Add(readiness.Name);
            if (predicate(outbox)) _selected.Add(outbox.Name);
            return Task.FromResult(Report(predicate(readiness) ? HealthStatus.Healthy : HealthStatus.Unhealthy));
        }

        public bool WasSelected(string name) => _selected.Contains(name);

        private static HealthCheckRegistration Registration(string name, string tag) =>
            new(name, new HealthyCheck(), HealthStatus.Unhealthy, [tag]);

        private static HealthReport Report(HealthStatus status) =>
            new(new Dictionary<string, HealthReportEntry>(), status, TimeSpan.Zero);

        private sealed class HealthyCheck : IHealthCheck
        {
            public Task<HealthCheckResult> CheckHealthAsync(
                HealthCheckContext context,
                CancellationToken cancellationToken = default) => Task.FromResult(HealthCheckResult.Healthy());
        }
    }
}
