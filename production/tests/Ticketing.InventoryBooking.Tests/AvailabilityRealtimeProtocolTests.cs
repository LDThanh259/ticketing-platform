using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Http.Connections.Client;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Ticketing.Core.Contracts;
using Ticketing.Inventory.Api.Hubs;
using Ticketing.Inventory.Realtime;
using Ticketing.Notification.Api.Hubs;
using Xunit;
using static Ticketing.InventoryBooking.Tests.AvailabilityRealtimeTestFakes;

namespace Ticketing.InventoryBooking.Tests;

/// <summary>
/// Hub protocol tests qua TestServer + SignalR client thật (đề án §7, transport
/// LongPolling để chạy được trong TestHost):
/// - negotiate/connect đúng endpoint; request không auth bị chặn;
/// - event chỉ tới đúng show group, không tới show khác;
/// - hai connection cùng show cùng nhận event;
/// - disconnect/reconnect và resubscribe nhận được event mới;
/// - NotificationHub tại /hubs/notifications vẫn hoạt động độc lập.
/// </summary>
public class AvailabilityRealtimeProtocolTests
{
    /// <summary>Authentication scheme test: authenticate mọi request có header đánh dấu.</summary>
    private sealed class TestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "TestScheme";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.ContainsKey("X-Test-User"))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, "protocol-test-user"),
                new Claim("sub", "00000000-0000-0000-0000-00000000abc1")
            ], SchemeName);
            var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName);
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }

    private sealed record ReceivedBatch(Guid ShowId, long Sequence);

    private static async Task<IHost> CreateHostAsync(FixedShowAccessibility checker)
    {
        var host = new HostBuilder()
            .ConfigureWebHost(webBuilder =>
            {
                webBuilder.UseTestServer();
                webBuilder.ConfigureServices(services =>
                {
                    services.AddRouting();
                    services.AddSignalR();
                    services.AddAuthorization();

                    services.AddAuthentication(TestAuthHandler.SchemeName)
                        .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });

                    services.AddSingleton<IShowAccessibilityChecker>(checker);
                });
                webBuilder.Configure(app =>
                {
                    app.UseRouting();
                    app.UseAuthentication();
                    app.UseAuthorization();
                    app.UseEndpoints(endpoints =>
                    {
                        endpoints.MapHub<AvailabilityHub>("/hubs/availability");
                        endpoints.MapHub<NotificationHub>("/hubs/notifications");
                    });
                });
            })
            .Build();
        await host.StartAsync();
        return host;
    }

    private static HubConnection CreateConnection(TestServer server, string path, bool authenticated = true)
    {
        return new HubConnectionBuilder()
            .WithUrl($"http://localhost{path}", options =>
            {
                options.Transports = HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => server.CreateHandler();
                options.SkipNegotiation = false;
                if (authenticated)
                {
                    options.Headers["X-Test-User"] = "protocol-test";
                }
            })
            .Build();
    }

    private static SignalRAvailabilityPublisher CreatePublisher(IHost host) =>
        new(host.Services.GetRequiredService<IHubContext<AvailabilityHub, IAvailabilityHubClient>>(),
            NullLogger<SignalRAvailabilityPublisher>.Instance);

    /// <summary>
    /// Đăng ký handler nhận AvailabilityBatch, trả về TCS chờ batch đầu tiên.
    /// Typed client (Hub&lt;TClient&gt;) gửi TOÀN BỘ record như MỘT argument.
    /// </summary>
    private static TaskCompletionSource<ReceivedBatch> OnBatch(HubConnection connection)
    {
        var tcs = new TaskCompletionSource<ReceivedBatch>(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.On<AvailabilityChangedBatchMessage>("AvailabilityBatch", message =>
        {
            tcs.TrySetResult(new ReceivedBatch(message.ShowId, message.Sequence));
        });
        return tcs;
    }

    [Fact]
    public async Task Negotiate_WithoutAuthentication_IsRejected()
    {
        using var host = await CreateHostAsync(new FixedShowAccessibility(true));
        var connection = CreateConnection(host.GetTestServer(), "/hubs/availability", authenticated: false);

        try
        {
            await Assert.ThrowsAnyAsync<Exception>(() => connection.StartAsync());
            Assert.Equal(HubConnectionState.Disconnected, connection.State);
        }
        finally
        {
            await connection.DisposeAsync();
            await host.StopAsync();
        }
    }

    [Fact]
    public async Task Connect_SubscribeShow_ReceivesBatchOnThatGroup()
    {
        using var host = await CreateHostAsync(new FixedShowAccessibility(true));
        var server = host.GetTestServer();
        var connection = CreateConnection(server, "/hubs/availability");
        var publisher = CreatePublisher(host);
        var showId = Guid.NewGuid();

        try
        {
            await connection.StartAsync();
            await connection.InvokeAsync("SubscribeShow", showId);

            var batchTcs = OnBatch(connection);
            await publisher.PublishAsync([new AvailabilityChangedPayload(
                showId, "Seat", Guid.NewGuid(), "Held", null, 1)]);

            var received = await batchTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(showId, received.ShowId);
        }
        finally
        {
            await connection.DisposeAsync();
            await host.StopAsync();
        }
    }

    [Fact]
    public async Task Event_GoesOnlyToSubscribedShowGroup_NotToOtherShow()
    {
        using var host = await CreateHostAsync(new FixedShowAccessibility(true));
        var server = host.GetTestServer();
        var connectionA = CreateConnection(server, "/hubs/availability");
        var connectionB = CreateConnection(server, "/hubs/availability");
        var publisher = CreatePublisher(host);
        var showA = Guid.NewGuid();
        var showB = Guid.NewGuid();

        try
        {
            await connectionA.StartAsync();
            await connectionB.StartAsync();
            await connectionA.InvokeAsync("SubscribeShow", showA);
            await connectionB.InvokeAsync("SubscribeShow", showB);

            var batchA = OnBatch(connectionA);
            var batchB = OnBatch(connectionB);

            // Chỉ phát cho show A
            await publisher.PublishAsync([new AvailabilityChangedPayload(
                showA, "Seat", Guid.NewGuid(), "Held", null, 2)]);

            var receivedA = await batchA.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(showA, receivedA.ShowId);

            // B không được nhận event của show A
            var leaked = await Task.WhenAny(batchB.Task, Task.Delay(1500));
            Assert.NotSame(batchB.Task, leaked);
        }
        finally
        {
            await connectionA.DisposeAsync();
            await connectionB.DisposeAsync();
            await host.StopAsync();
        }
    }

    [Fact]
    public async Task TwoConnectionsSameShow_BothReceiveEvent()
    {
        using var host = await CreateHostAsync(new FixedShowAccessibility(true));
        var server = host.GetTestServer();
        var first = CreateConnection(server, "/hubs/availability");
        var second = CreateConnection(server, "/hubs/availability");
        var publisher = CreatePublisher(host);
        var showId = Guid.NewGuid();

        try
        {
            foreach (var conn in new[] { first, second })
            {
                await conn.StartAsync();
                await conn.InvokeAsync("SubscribeShow", showId);
            }

            var batchFirst = OnBatch(first);
            var batchSecond = OnBatch(second);

            await publisher.PublishAsync([new AvailabilityChangedPayload(
                showId, "Bucket", Guid.NewGuid(), "Released", 50, 3)]);

            await batchFirst.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await batchSecond.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            await first.DisposeAsync();
            await second.DisposeAsync();
            await host.StopAsync();
        }
    }

    [Fact]
    public async Task Reconnect_AndResubscribe_ReceivesNewEvents()
    {
        using var host = await CreateHostAsync(new FixedShowAccessibility(true));
        var server = host.GetTestServer();
        var publisher = CreatePublisher(host);
        var showId = Guid.NewGuid();
        var connection = CreateConnection(server, "/hubs/availability");

        try
        {
            await connection.StartAsync();
            await connection.InvokeAsync("SubscribeShow", showId);
            await connection.StopAsync();

            // Reconnect + resubscribe (FE làm đúng trình tự này sau onreconnected — đề án C.3)
            await connection.StartAsync();
            await connection.InvokeAsync("SubscribeShow", showId);

            var batch = OnBatch(connection);
            await publisher.PublishAsync([new AvailabilityChangedPayload(
                showId, "Seat", Guid.NewGuid(), "Sold", null, 4)]);

            var received = await batch.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(showId, received.ShowId);
        }
        finally
        {
            await connection.DisposeAsync();
            await host.StopAsync();
        }
    }

    [Fact]
    public async Task SubscribeShow_UnknownOrClosedShow_ThrowsHubException()
    {
        using var host = await CreateHostAsync(new FixedShowAccessibility(false));
        var connection = CreateConnection(host.GetTestServer(), "/hubs/availability");

        try
        {
            await connection.StartAsync();
            await Assert.ThrowsAnyAsync<HubException>(
                () => connection.InvokeAsync("SubscribeShow", Guid.NewGuid()));
        }
        finally
        {
            await connection.DisposeAsync();
            await host.StopAsync();
        }
    }

    [Fact]
    public async Task NotificationHub_RemainsIndependentOfAvailability()
    {
        using var host = await CreateHostAsync(new FixedShowAccessibility(true));
        var server = host.GetTestServer();
        var connection = CreateConnection(server, "/hubs/notifications");
        // Phải trùng với "sub" trong TestAuthHandler — NotificationHub lấy userId từ claims.
        var userId = Guid.Parse("00000000-0000-0000-0000-00000000abc1");
        var notificationTcs =
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        try
        {
            await connection.StartAsync();
            await connection.InvokeAsync("RegisterUser");

            connection.On<object>("ReceiveNotification", _ => notificationTcs.TrySetResult(true));

            // Gửi notification tới user group qua NotificationHub context
            var notificationHub = host.Services
                .GetRequiredService<IHubContext<NotificationHub, INotificationHubClient>>();
            await notificationHub.Clients.Group(userId.ToString()).ReceiveNotification(new { id = 1 });

            var notified = await notificationTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(notified);
        }
        finally
        {
            await connection.DisposeAsync();
            await host.StopAsync();
        }
    }
}
