using System.Reflection;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;
using Xunit;

namespace Ticketing.Catalog.Tests.Domain;

/// <summary>
/// Unit tests cho TicketType — state machine (3.3), invariant (2,3,4,5,6),
/// và đặc biệt là capacity immutability (quyết định 5).
/// </summary>
public class TicketTypeTests
{
    private static readonly Guid ShowId = Guid.NewGuid();
    private static readonly Guid SectionId = Guid.NewGuid();
    private static readonly DateTime Past = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Future = new(2030, 6, 1, 0, 0, 0, DateTimeKind.Utc);

    private static TicketType CreateValid(DateTime? saleStart = null, DateTime? saleEnd = null, DateTime? now = null) =>
        TicketType.Create(
            ShowId, seatMapSectionId: null, name: "GA", price: 100m, capacity: 50,
            minPerOrder: 1, maxPerOrder: 10,
            saleStartAt: saleStart ?? Past, saleEndAt: saleEnd ?? Past.AddDays(60),
            now: now ?? Past.AddDays(10));

    // ============ Validation at creation ============

    [Fact]
    public void Create_EmptyName_Throws()
    {
        Assert.Throws<ArgumentException>(() => TicketType.Create(
            ShowId, null, "   ", 100m, 50, 1, 10, Past, Past.AddDays(30), Past));
    }

    [Fact]
    public void Create_NegativePrice_Throws()
    {
        Assert.Throws<ArgumentException>(() => TicketType.Create(
            ShowId, null, "GA", -1m, 50, 1, 10, Past, Past.AddDays(30), Past));
    }

    [Fact]
    public void Create_NegativeCapacity_Throws()
    {
        Assert.Throws<ArgumentException>(() => TicketType.Create(
            ShowId, null, "GA", 100m, -1, 1, 10, Past, Past.AddDays(30), Past));
    }

    [Fact]
    public void Create_MinPerOrderLessThan1_Throws()
    {
        Assert.Throws<ArgumentException>(() => TicketType.Create(
            ShowId, null, "GA", 100m, 50, 0, 10, Past, Past.AddDays(30), Past));
    }

    [Fact]
    public void Create_MaxPerOrderLessThanMin_Throws()
    {
        Assert.Throws<ArgumentException>(() => TicketType.Create(
            ShowId, null, "GA", 100m, 50, 5, 3, Past, Past.AddDays(30), Past));
    }

    [Fact]
    public void Create_SaleEndAtBeforeSaleStartAt_Throws()
    {
        Assert.Throws<ArgumentException>(() => TicketType.Create(
            ShowId, null, "GA", 100m, 50, 1, 10, Past.AddDays(10), Past, Past));
    }

    // ============ Initial status ============

    [Fact]
    public void Create_PastSaleStart_OnSale()
    {
        var tt = CreateValid(saleStart: Past, saleEnd: Past.AddDays(30));
        Assert.Equal(TicketTypeStatus.OnSale, tt.Status);
    }

    [Fact]
    public void Create_FutureSaleStart_Scheduled()
    {
        var tt = TicketType.Create(
            ShowId, null, "VIP", 200m, 30, 1, 5,
            saleStartAt: Future, saleEndAt: Future.AddDays(30),
            now: Past);
        Assert.Equal(TicketTypeStatus.Scheduled, tt.Status);
    }

    // ============ Capacity immutability (quyết định 5) ============

    [Fact]
    public void Capacity_Setter_IsPrivate()
    {
        var prop = typeof(TicketType).GetProperty(nameof(TicketType.Capacity))!;
        Assert.NotNull(prop.SetMethod);
        Assert.True(prop.SetMethod!.IsPrivate,
            "Capacity setter must be private — immutable after creation.");
    }

    [Fact]
    public void Capacity_NoPublicMutatingMethod()
    {
        // Không được có phương thức public instance nào chứa "Capacity" trong tên
        // (ngoại trừ accessor get_Capacity và property).
        var methods = typeof(TicketType).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName && m.Name.Contains("Capacity", StringComparison.OrdinalIgnoreCase))
            .Select(m => m.Name)
            .ToList();
        Assert.Empty(methods);

        // Đặc biệt kiểm tra không có SetCapacity / UpdateCapacity
        Assert.Null(typeof(TicketType).GetMethod("SetCapacity", BindingFlags.Public | BindingFlags.Instance));
        Assert.Null(typeof(TicketType).GetMethod("UpdateCapacity", BindingFlags.Public | BindingFlags.Instance));
    }

    [Fact]
    public void Capacity_Value_DoesNotChange()
    {
        var tt = CreateValid();
        var original = tt.Capacity;

        tt.Close();
        // Sau khi gọi Close, capacity không thay đổi
        Assert.Equal(original, tt.Capacity);

        tt.MarkSoldOut();
        Assert.Equal(original, tt.Capacity);
    }

    // ============ State machine (3.3) ============

    [Fact]
    public void Close_TransitionsToClosed()
    {
        var tt = CreateValid();

        tt.Close();

        Assert.Equal(TicketTypeStatus.Closed, tt.Status);
    }

    [Fact]
    public void Close_Idempotent()
    {
        var tt = CreateValid();
        tt.Close();
        tt.Close(); // second call — should not throw

        Assert.Equal(TicketTypeStatus.Closed, tt.Status);
    }

    [Fact]
    public void MarkSoldOut_FromOnSale_SoldOut()
    {
        var tt = CreateValid();
        Assert.Equal(TicketTypeStatus.OnSale, tt.Status); // Past sale start

        tt.MarkSoldOut();

        Assert.Equal(TicketTypeStatus.SoldOut, tt.Status);
    }

    [Fact]
    public void MarkSoldOut_AfterClosed_StaysClosed()
    {
        var tt = CreateValid();
        tt.Close();

        tt.MarkSoldOut();

        Assert.Equal(TicketTypeStatus.Closed, tt.Status); // Closed ưu tiên
    }

    [Fact]
    public void MarkOnSale_FromScheduled_Transitions()
    {
        var tt = TicketType.Create(
            ShowId, null, "VIP", 200m, 30, 1, 5,
            saleStartAt: Future, saleEndAt: Future.AddDays(30),
            now: Past);
        Assert.Equal(TicketTypeStatus.Scheduled, tt.Status);

        tt.MarkOnSale(now: Future);

        Assert.Equal(TicketTypeStatus.OnSale, tt.Status);
    }

    [Fact]
    public void MarkOnSale_FromOnSale_Noop()
    {
        var tt = CreateValid();
        Assert.Equal(TicketTypeStatus.OnSale, tt.Status);

        tt.MarkOnSale(now: Past.AddDays(5));

        Assert.Equal(TicketTypeStatus.OnSale, tt.Status); // không thay đổi
    }

    // ============ Tích hợp Reserved Seating (SeatMapSectionId) ============

    [Fact]
    public void Create_ReservedSeating_SetsSeatMapSectionId()
    {
        var tt = TicketType.Create(
            ShowId, seatMapSectionId: SectionId, name: "VIP A", price: 300m, capacity: 40,
            minPerOrder: 1, maxPerOrder: 5,
            saleStartAt: Past, saleEndAt: Past.AddDays(30), now: Past);

        Assert.Equal(SectionId, tt.SeatMapSectionId);
    }

    [Fact]
    public void Create_GeneralAdmission_SeatMapSectionIdIsNull()
    {
        var tt = CreateValid();

        Assert.Null(tt.SeatMapSectionId);
    }
}