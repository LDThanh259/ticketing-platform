using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Ticketing.Core.Contracts;
using Ticketing.Inventory.Api.Hubs;
using Ticketing.Inventory.Realtime;
using Xunit;
using static Ticketing.InventoryBooking.Tests.AvailabilityRealtimeTestFakes;

namespace Ticketing.InventoryBooking.Tests;

/// <summary>
/// Unit test AvailabilityHub với fakes (đề án §7):
/// - SubscribeShow add connection vào đúng group;
/// - idempotent;
/// - từ chối show không tồn tại/không được phép;
/// - UnsubscribeShow remove khỏi group;
/// - group name chỉ tạo từ server theo GUID chuẩn hóa "N".
/// </summary>
public class AvailabilityHubTests
{
    private const string ConnectionId = "conn-1";

    private static AvailabilityHub CreateHub(
        FakeGroupManager groups,
        IShowAccessibilityChecker checker)
    {
        var config = new ConfigurationBuilder().Build();
        var hub = new AvailabilityHub(checker, config, NullLogger<AvailabilityHub>.Instance);
        hub.Context = new FakeHubCallerContext(ConnectionId);
        hub.Groups = groups;
        return hub;
    }

    [Fact]
    public async Task SubscribeShow_AddsConnectionToExpectedGroup()
    {
        var groups = new FakeGroupManager();
        var showId = Guid.NewGuid();
        var hub = CreateHub(groups, new FixedShowAccessibility(result: true));

        await hub.SubscribeShow(showId);

        Assert.Contains(ConnectionId, groups.ConnectionsOf(SignalRAvailabilityPublisher.GroupName(showId)));
    }

    [Fact]
    public async Task SubscribeShow_IsIdempotent()
    {
        var groups = new FakeGroupManager();
        var showId = Guid.NewGuid();
        var hub = CreateHub(groups, new FixedShowAccessibility(result: true));

        await hub.SubscribeShow(showId);
        await hub.SubscribeShow(showId);

        // Vẫn chỉ MỘT connection trong group, không lỗi
        var connections = groups.ConnectionsOf(SignalRAvailabilityPublisher.GroupName(showId));
        Assert.Single(connections);
        Assert.Equal(ConnectionId, connections.Single());
    }

    [Fact]
    public async Task SubscribeShow_RejectsUnknownOrClosedShow()
    {
        var groups = new FakeGroupManager();
        var unknownShow = Guid.NewGuid();
        var hub = CreateHub(groups, new FixedShowAccessibility(result: false));

        await Assert.ThrowsAsync<HubException>(() => hub.SubscribeShow(unknownShow));

        // Không được add group khi validate fail
        Assert.Empty(groups.ConnectionsOf(SignalRAvailabilityPublisher.GroupName(unknownShow)));
    }

    [Fact]
    public async Task SubscribeShow_ValidatesShowThroughAccessibilityChecker()
    {
        var checker = new FixedShowAccessibility(result: true);
        var showId = Guid.NewGuid();
        var hub = CreateHub(new FakeGroupManager(), checker);

        await hub.SubscribeShow(showId);

        // Hub phải hỏi checker (show tồn tại + public) — không tin client truyền gì nhận nấy.
        Assert.Contains(showId, checker.AskedShows);
    }

    [Fact]
    public async Task UnsubscribeShow_RemovesConnectionFromExpectedGroup()
    {
        var groups = new FakeGroupManager();
        var showId = Guid.NewGuid();
        var hub = CreateHub(groups, new FixedShowAccessibility(result: true));

        await hub.SubscribeShow(showId);
        await hub.UnsubscribeShow(showId);

        Assert.Empty(groups.ConnectionsOf(SignalRAvailabilityPublisher.GroupName(showId)));
    }

    [Fact]
    public async Task UnsubscribeShow_UnknownShow_IsNoop()
    {
        var groups = new FakeGroupManager();
        var showId = Guid.NewGuid();
        var hub = CreateHub(groups, new FixedShowAccessibility(result: true));

        // Unsubscribe show chưa từng subscribe không được ném lỗi
        var exception = await Record.ExceptionAsync(() => hub.UnsubscribeShow(showId));
        Assert.Null(exception);
    }

    [Fact]
    public void GroupName_NormalizesGuidWithoutUserInput()
    {
        // Group name chỉ chứa GUID format "N" (32 ký tự hex, không dấu gạch) —
        // không có chỗ cho user input ngoài showId.
        var showId = Guid.NewGuid();
        var groupName = SignalRAvailabilityPublisher.GroupName(showId);

        Assert.StartsWith("availability:show:", groupName);
        Assert.Equal("availability:show:" + showId.ToString("N"), groupName);
        Assert.DoesNotContain("-", groupName);
    }

    [Fact]
    public async Task SubscribeShow_RejectsWhenConnectionExceedsLimit()
    {
        var groups = new FakeGroupManager();
        var checker = new FixedShowAccessibility(result: true);
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Inventory:MaxAvailabilitySubscriptionsPerConnection"] = "1"
            })
            .Build();
        var hub = new AvailabilityHub(checker, config, NullLogger<AvailabilityHub>.Instance)
        {
            Context = new FakeHubCallerContext("conn-limit"),
            Groups = groups
        };
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        await hub.SubscribeShow(first);
        await Assert.ThrowsAsync<HubException>(() => hub.SubscribeShow(second));

        Assert.Contains("conn-limit", groups.ConnectionsOf(SignalRAvailabilityPublisher.GroupName(first)));
        Assert.Empty(groups.ConnectionsOf(SignalRAvailabilityPublisher.GroupName(second)));
    }
}
