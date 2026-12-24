using Microsoft.EntityFrameworkCore;
using Ticketing.Admission.Application;
using Ticketing.Admission.Domain;
using Ticketing.Admission.Persistence;
using Ticketing.Booking.Application.Queries;
using Ticketing.Booking.Domain;
using Ticketing.Booking.Infrastructure.Persistence;
using Ticketing.Payment.Application;
using Ticketing.Payment.Domain;
using Ticketing.Payment.Persistence;
using Ticketing.Inventory.Application;
using Ticketing.Inventory.Domain;
using Ticketing.Inventory.Domain.Enums;
using Ticketing.Inventory.Infrastructure.Persistence;
using Ticketing.Ticketing.Application;
using Ticketing.Ticketing.Domain;
using Ticketing.Ticketing.Persistence;
using Xunit;

namespace Ticketing.OrganizerCenter.Tests;

/// <summary>
/// Bốn read service ghép nên ba màn hình Tổng quan / Thành viên / Báo cáo.
///
/// <para>Đây là nơi quyết định "số liệu thật" của Ban tổ chức. Nguyên tắc bị ràng buộc ở đây:
/// mỗi chỉ số đọc từ đúng module sở hữu nó, và KHÔNG module nào suy ra số từ số khác —
/// suy ra "đã bán" từ capacity là đoán, không phải dữ liệu.</para>
///
/// <para>Scope được đưa xuống dưới dạng <c>showIds</c>, nên mọi test ở đây cũng kiểm tra
/// rằng dữ liệu của show NGOÀI danh sách không lọt vào kết quả.</para>
/// </summary>
public sealed class OrganizerSalesQueryTests
{
    private static readonly DateTime Now = new(2026, 6, 15, 12, 0, 0, DateTimeKind.Utc);

    // ============================================================
    // Vé đã phát hành (Ticketing) — nguồn duy nhất của "người tham dự"
    // ============================================================

    [Fact]
    public async Task TongVe_TachIssuedVaRevoked_TheoShow()
    {
        using var holder = NewTicketing();
        var db = holder.Context;
        var showA = Guid.NewGuid();
        var showB = Guid.NewGuid();
        AddTicket(db, showA, TicketStatus.Issued);
        AddTicket(db, showA, TicketStatus.Issued);
        AddTicket(db, showA, TicketStatus.Revoked);
        AddTicket(db, showB, TicketStatus.Issued);
        db.SaveChanges();

        var totals = await new OrganizerTicketQueries(db).GetTotalsAsync([showA, showB]);

        Assert.Equal(3, totals.IssuedCount);
        Assert.Equal(1, totals.RevokedCount);
        Assert.Equal(2, totals.ByShow.Single(s => s.ShowId == showA).IssuedCount);
        Assert.Equal(1, totals.ByShow.Single(s => s.ShowId == showB).IssuedCount);
    }

    [Fact]
    public async Task TongVe_ShowNgoiScopeKhongDuocTinh()
    {
        using var holder = NewTicketing();
        var db = holder.Context;
        var mine = Guid.NewGuid();
        var otherEventShow = Guid.NewGuid();
        AddTicket(db, mine, TicketStatus.Issued);
        AddTicket(db, otherEventShow, TicketStatus.Issued);
        AddTicket(db, otherEventShow, TicketStatus.Issued);
        db.SaveChanges();

        var totals = await new OrganizerTicketQueries(db).GetTotalsAsync([mine]);

        Assert.Equal(1, totals.IssuedCount);
    }

    [Fact]
    public async Task DanhSachVe_PhanTrangVaLocTheoTrangThaiVaShow()
    {
        using var holder = NewTicketing();
        var db = holder.Context;
        var showA = Guid.NewGuid();
        var showB = Guid.NewGuid();
        for (var i = 0; i < 3; i++) AddTicket(db, showA, TicketStatus.Issued);
        AddTicket(db, showA, TicketStatus.Revoked);
        AddTicket(db, showB, TicketStatus.Issued);
        db.SaveChanges();
        var queries = new OrganizerTicketQueries(db);

        var issuedPage1 = await queries.ListAsync([showA, showB], null, TicketStatus.Issued, 1, 3);
        var issuedPage2 = await queries.ListAsync([showA, showB], null, TicketStatus.Issued, 2, 3);

        Assert.Equal(4, issuedPage1.TotalCount);
        Assert.Equal(2, issuedPage1.TotalPages);
        Assert.Equal(3, issuedPage1.Items.Count);
        Assert.Single(issuedPage2.Items);
        // Không lặp dòng giữa các trang — sắp xếp phải ổn định (CreatedAt rồi Id).
        Assert.Empty(issuedPage1.Items.Select(t => t.TicketId)
            .Intersect(issuedPage2.Items.Select(t => t.TicketId)));

        var revoked = await queries.ListAsync([showA, showB], null, TicketStatus.Revoked, 1, 20);
        Assert.Equal(1, revoked.TotalCount);

        var onlyShowB = await queries.ListAsync([showA, showB], showB, null, 1, 20);
        Assert.Equal(1, onlyShowB.TotalCount);
    }

    [Fact]
    public async Task TrangVuotQuaTrangCuoi_VanGiuTotalCountDeKhongBiBaoLaSuKienChuaVe()
    {
        using var holder = NewTicketing();
        var db = holder.Context;
        var show = Guid.NewGuid();
        for (var i = 0; i < 4; i++) AddTicket(db, show, TicketStatus.Issued);
        db.SaveChanges();
        var queries = new OrganizerTicketQueries(db);

        // Trang 9 với pageSize 2 nằm ngoài vùng dữ liệu (chỉ có 2 trang).
        var page = await queries.ListAsync([show], null, TicketStatus.Issued, 9, 2);

        Assert.Empty(page.Items);
        // Trang rỗng KHÔNG đồng nghĩa tổng bằng 0. Controller từng thay kết quả bằng
        // PagedResult.Empty ở đây làm UI báo "chưa có vé nào" và ẩn phân trang.
        Assert.Equal(4, page.TotalCount);
        Assert.Equal(2, page.TotalPages);
        Assert.True(page.HasPrevious);
        Assert.False(page.HasNext);
    }

    [Fact]
    public async Task LocShowKhongThuocSuKien_ChoRaTrangRongThayViTraVeDuLieuShowKhac()
    {
        using var holder = NewTicketing();
        var db = holder.Context;
        var mine = Guid.NewGuid();
        var foreign = Guid.NewGuid();
        AddTicket(db, mine, TicketStatus.Issued);
        AddTicket(db, foreign, TicketStatus.Issued);
        db.SaveChanges();

        // `showId` do client gửi lên; nếu chỉ lọc `t.ShowId == showId` mà không kiểm tra
        // nó thuộc showIds thì showId của sự kiện khác sẽ lọt vào kết quả.
        var page = await new OrganizerTicketQueries(db).ListAsync([mine], foreign, null, 1, 20);

        Assert.Empty(page.Items);
        Assert.Equal(0, page.TotalCount);
    }

    // ============================================================
    // Đơn hàng (Booking) — gross chỉ từ đơn Paid
    // ============================================================

    [Fact]
    public async Task TonKho_GomGAvaGhe_ChiTrongPhanViShow()
    {
        using var holder = NewInventory();
        var db = holder.Context;
        var show = Guid.NewGuid();
        var gaType = Guid.NewGuid();
        var seatType = Guid.NewGuid();
        db.InventoryBuckets.Add(new InventoryBucket
        {
            Id = Guid.NewGuid(), ShowId = show, TicketTypeId = gaType,
            SellableCapacity = 10, SoldQuantity = 3, HeldQuantity = 2,
        });
        AddInventoryUnit(db, show, seatType, InventoryUnitStatus.Available);
        AddInventoryUnit(db, show, seatType, InventoryUnitStatus.Held);
        AddInventoryUnit(db, show, seatType, InventoryUnitStatus.Sold);
        AddInventoryUnit(db, show, seatType, InventoryUnitStatus.Blocked);
        db.InventoryBuckets.Add(new InventoryBucket
        {
            Id = Guid.NewGuid(), ShowId = Guid.NewGuid(), TicketTypeId = Guid.NewGuid(),
            SellableCapacity = 100, SoldQuantity = 1, HeldQuantity = 1,
        });
        db.SaveChanges();

        var inventory = await new OrganizerInventoryQueries(db).GetByShowIdsAsync([show]);

        var ga = inventory.Single(row => row.TicketTypeId == gaType);
        Assert.Equal(10, ga.Capacity);
        Assert.Equal(3, ga.Sold);
        Assert.Equal(2, ga.Held);
        Assert.Equal(5, ga.Available);
        var seats = inventory.Single(row => row.TicketTypeId == seatType);
        Assert.Equal(4, seats.Capacity);
        Assert.Equal(1, seats.Sold);
        Assert.Equal(1, seats.Held);
        Assert.Equal(1, seats.Available);
        Assert.Equal(1, seats.Blocked);
        Assert.Equal(2, inventory.Count);
    }

    [Fact]
    public async Task TongDoanhThu_ChiTinhDonPaid_KhongTinhGioChuaThanhToan()
    {
        using var holder = NewBooking();
        var db = holder.Context;
        var show = Guid.NewGuid();
        AddOrder(db, show, OrderStatus.Paid, 400_000, Now.AddDays(-1));
        AddOrder(db, show, OrderStatus.PendingPayment, 900_000);
        AddOrder(db, show, OrderStatus.Expired, 700_000);
        // Tiền ĐÃ thu nhưng còn nợ hoàn: không phải doanh thu đã ghi nhận.
        AddOrder(db, show, OrderStatus.LateSuccessRefundPending, 500_000);
        db.SaveChanges();

        var totals = await new OrganizerOrderQueries(db).GetTotalsAsync([show], null, null);

        Assert.Equal(1, totals.PaidOrderCount);
        Assert.Equal(400_000, totals.GrossAmountMinor);
    }

    [Fact]
    public async Task KhoangRong_TranCurrencyCuaSuKienKhongPhaiVNDMacDinh()
    {
        using var holder = NewBooking();
        var db = holder.Context;
        var show = Guid.NewGuid();
        db.SaveChanges();

        // Sự kiện dùng USD nhưng khoảng lọc chưa có đơn Paid nào. Trả "VND" cứng ở đây
        // khiến báo cáo hiện "0 VND" cho một sự kiện tính tiền bằng USD.
        var totals = await new OrganizerOrderQueries(db).GetTotalsAsync([show], null, null, "USD");

        Assert.Equal("USD", totals.Currency);
        Assert.Equal(0, totals.PaidOrderCount);
    }

    [Fact]
    public async Task KhongCoShow_TranCurrencyCuaSuKien()
    {
        using var holder = NewBooking();
        var db = holder.Context;
        db.SaveChanges();

        // Nhánh `showIds.Count == 0` chạy trước cả khi query DB — cũng phải giữ currency.
        var totals = await new OrganizerOrderQueries(db).GetTotalsAsync([], null, null, "USD");

        Assert.Equal("USD", totals.Currency);
    }

    [Fact]
    public async Task CoDonPaid_giuCurrencyCuaDonThucTe()
    {
        using var holder = NewBooking();
        var db = holder.Context;
        var show = Guid.NewGuid();
        AddOrder(db, show, OrderStatus.Paid, 400_000, Now.AddDays(-1));
        db.SaveChanges();

        // Dữ liệu thật vẫn thắng fallback: nếu một đơn lệch khỏi currency sự kiện thì đây
        // là bằng chứng, không phải chỗ để "chuẩn hoá" âm thầm.
        var totals = await new OrganizerOrderQueries(db).GetTotalsAsync([show], null, null, "USD");

        Assert.Equal("VND", totals.Currency);
    }

    [Fact]
    public async Task DoanhThuTheoKhoang_LocTrenPaidAtVaKhanVienMoVaTo()
    {
        using var holder = NewBooking();
        var db = holder.Context;
        var show = Guid.NewGuid();
        AddOrder(db, show, OrderStatus.Paid, 100_000, Now.AddDays(-10));   // ngoài khoảng
        AddOrder(db, show, OrderStatus.Paid, 200_000, Now.AddDays(-4));    // đúng mốc `from`
        AddOrder(db, show, OrderStatus.Paid, 300_000, Now.AddDays(-3));    // trong khoảng
        AddOrder(db, show, OrderStatus.Paid, 400_000, Now.AddDays(-1));    // ngoài khoảng
        db.SaveChanges();
        var queries = new OrganizerOrderQueries(db);

        // [from, toExclusive): mốc `from` có mặt, mốc `to` bị loại — nên khoảng này chỉ chứa
        // đúng đơn 200k (đơn 300k nằm đúng mốc `to` nên không được tính).
        var totals = await queries.GetTotalsAsync([show], Now.AddDays(-4), Now.AddDays(-3));
        Assert.Equal(1, totals.PaidOrderCount);
        Assert.Equal(200_000, totals.GrossAmountMinor);

        // Nới mốc trên thêm 1 giây thì đơn 300k mới lọt vào.
        var inclusive = await queries.GetTotalsAsync([show], Now.AddDays(-4), Now.AddDays(-3).AddSeconds(1));
        Assert.Equal(2, inclusive.PaidOrderCount);
        Assert.Equal(500_000, inclusive.GrossAmountMinor);
    }

    [Fact]
    public async Task DoanhThu_ShowKhacKhongLaiDuoc()
    {
        using var holder = NewBooking();
        var db = holder.Context;
        var mine = Guid.NewGuid();
        var other = Guid.NewGuid();
        AddOrder(db, mine, OrderStatus.Paid, 100_000, Now);
        AddOrder(db, other, OrderStatus.Paid, 900_000, Now);
        db.SaveChanges();

        var totals = await new OrganizerOrderQueries(db).GetTotalsAsync([mine], null, null);

        Assert.Equal(100_000, totals.GrossAmountMinor);
    }

    [Fact]
    public async Task TheoHangVe_DungUngNguonVoiDoanhThu_DeTienVaSoVeLuonKhop()
    {
        using var holder = NewBooking();
        var db = holder.Context;
        var show = Guid.NewGuid();
        var vip = Guid.NewGuid();
        var standard = Guid.NewGuid();
        var queries = new OrganizerOrderQueries(db);
        // Số tiền đơn = tổng giá dòng (3 × 200k và 2 × 250k): nhờ vậy bất biến "tiền theo hạng vé
        // bằng gross revenue" là một khẳng định thật chứ không phải món quà cho dữ liệu.
        AddOrder(db, show, OrderStatus.Paid, 600_000, Now, [(standard, 200_000, 3)]);
        AddOrder(db, show, OrderStatus.Paid, 500_000, Now, [(vip, 250_000, 2)]);
        // Giỏ chưa thành tiền: có hàng trong order_items nhưng KHÔNG được tính là vé đã bán.
        AddOrder(db, show, OrderStatus.PendingPayment, 900_000, null, [(standard, 900_000, 9)]);
        db.SaveChanges();

        var totals = await queries.GetTicketTypeTotalsAsync([show], null, null);

        Assert.Equal(2, totals.Count);
        Assert.Equal(3, totals.Single(t => t.TicketTypeId == standard).TicketQuantity);
        Assert.Equal(600_000, totals.Single(t => t.TicketTypeId == standard).RevenueMinor);
        Assert.Equal(2, totals.Single(t => t.TicketTypeId == vip).TicketQuantity);
        Assert.Equal(500_000, totals.Single(t => t.TicketTypeId == vip).RevenueMinor);
        Assert.Equal(1_100_000, totals.Sum(t => t.RevenueMinor));
        Assert.Equal(1_100_000, (await queries.GetTotalsAsync([show], null, null)).GrossAmountMinor);
    }

    [Fact]
    public async Task TimKiemDon_ChiKhopEmailKhongLoTrenTenHoacDienThoai()
    {
        using var holder = NewBooking();
        var db = holder.Context;
        var show = Guid.NewGuid();
        AddOrder(db, show, OrderStatus.Paid, 100_000, Now, email: "an.nguyen@example.com", name: "An Nguyen", phone: "0900000001");
        AddOrder(db, show, OrderStatus.Paid, 100_000, Now, email: "binh.tran@example.com", name: "Binh", phone: "0900000002");
        db.SaveChanges();
        var queries = new OrganizerOrderQueries(db);

        var byEmail = await queries.ListAsync([show], null, null, "AN.NGUYEN@", 1, 20, includeBuyerEmail: false);
        Assert.Equal(1, byEmail.TotalCount);

        // Tên và điện thoại cũng là PII: tìm mù theo chúng biến màn hình thành công cụ dò
        // xem ai đã mua vé. Endpoint chỉ lộ kết quả khớp dựa trên trường đã công khai.
        var byName = await queries.ListAsync([show], null, null, "An Nguyen", 1, 20, includeBuyerEmail: false);
        Assert.Equal(0, byName.TotalCount);
    }

    [Fact]
    public async Task XuHuongBanHang_GomDonVaVeTheoNgayChiTrongPhanViShow()
    {
        using var holder = NewBooking();
        var db = holder.Context;
        var show = Guid.NewGuid();
        var type = Guid.NewGuid();
        AddOrder(db, show, OrderStatus.Paid, 200_000, Now.Date.AddDays(-2).AddHours(8), [(type, 100_000, 2)]);
        AddOrder(db, show, OrderStatus.Paid, 300_000, Now.Date.AddDays(-2).AddHours(10), [(type, 100_000, 3)]);
        AddOrder(db, show, OrderStatus.Paid, 400_000, Now.Date.AddDays(-1).AddHours(9), [(type, 100_000, 4)]);
        AddOrder(db, show, OrderStatus.PendingPayment, 900_000, null, [(type, 100_000, 9)]);
        AddOrder(db, Guid.NewGuid(), OrderStatus.Paid, 800_000, Now.Date.AddDays(-2), [(type, 100_000, 8)]);
        db.SaveChanges();

        var days = await new OrganizerOrderQueries(db).GetSalesByDayAsync(
            [show], Now.Date.AddDays(-3), Now.Date);

        Assert.Equal(2, days.Count);
        Assert.Equal(2, days[0].PaidOrders);
        Assert.Equal(5, days[0].TicketsSold);
        Assert.Equal(500_000, days[0].GrossRevenueMinor);
        Assert.Equal(1, days[1].PaidOrders);
        Assert.Equal(4, days[1].TicketsSold);
    }

    [Fact]
    public async Task XuHuongBanHang_ChiaNgayTheoMuiGioSuKien()
    {
        using var holder = NewBooking();
        var db = holder.Context;
        var show = Guid.NewGuid();
        var type = Guid.NewGuid();
        var day = Now.Date; // 15/06 UTC
        // 18:00 UTC ngày 14 = 01:00 ngày 15 ở Việt Nam (UTC+7): cùng ngày địa phương với đơn 09:00 UTC ngày 15.
        AddOrder(db, show, OrderStatus.Paid, 200_000, day.AddDays(-1).AddHours(18), [(type, 100_000, 2)]);
        AddOrder(db, show, OrderStatus.Paid, 300_000, day.AddHours(9), [(type, 100_000, 3)]);
        // 16:59 UTC ngày 15 = 23:59 ngày 15 ở Việt Nam; 17:00 UTC đã sang ngày 16.
        AddOrder(db, show, OrderStatus.Paid, 100_000, day.AddHours(16).AddMinutes(59), [(type, 100_000, 1)]);
        AddOrder(db, show, OrderStatus.Paid, 400_000, day.AddHours(17), [(type, 100_000, 4)]);
        db.SaveChanges();

        var zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");
        var days = await new OrganizerOrderQueries(db).GetSalesByLocalDayAsync(
            [show], day.AddDays(-3), day.AddDays(2), zone);

        Assert.Equal(2, days.Count);
        Assert.Equal(day.AddHours(-7), days[0].DateUtc); // nửa đêm 15/06 giờ VN
        Assert.Equal(3, days[0].PaidOrders);
        Assert.Equal(6, days[0].TicketsSold);
        Assert.Equal(600_000, days[0].GrossRevenueMinor);
        Assert.Equal(day.AddHours(17), days[1].DateUtc);
        Assert.Equal(4, days[1].TicketsSold);
    }

    [Fact]
    public async Task DanhSachDon_FacetDemTheoTrangThaiHieuLuc_KhopVoiLocStatus()
    {
        using var holder = NewBooking();
        var db = holder.Context;
        var show = Guid.NewGuid();
        AddOrder(db, show, OrderStatus.Paid, 100_000);
        AddOrder(db, show, OrderStatus.Paid, 100_000);
        AddOrder(db, show, OrderStatus.PendingPayment, 100_000);   // ExpiresAt = Now + 15 phút
        AddOrder(db, show, OrderStatus.Expired, 100_000);
        AddOrder(db, show, OrderStatus.Refunded, 100_000);
        db.SaveChanges();

        var scoped = db.Orders.AsNoTracking();
        var beforeExpiry = await OrderListQuery.CountStatusFacetsAsync(scoped, Now);
        var afterExpiry = await OrderListQuery.CountStatusFacetsAsync(scoped, Now.AddHours(1));

        Assert.Equal(5, beforeExpiry["all"]);
        Assert.Equal(2, beforeExpiry["paid"]);
        Assert.Equal(1, beforeExpiry["pendingPayment"]);
        Assert.Equal(1, beforeExpiry["expired"]);
        Assert.Equal(0, beforeExpiry["refundPending"]);
        // Đơn chờ thanh toán quá hạn được tính là Expired, giống cột status của từng dòng.
        Assert.Equal(0, afterExpiry["pendingPayment"]);
        Assert.Equal(2, afterExpiry["expired"]);

        foreach (var (status, expected) in new[] { ("Expired", 2), ("PendingPayment", 0), ("paid", 2) })
        {
            Assert.True(OrderListQuery.TryApplyStatus(scoped, status, Now.AddHours(1), out var filtered));
            Assert.Equal(expected, await filtered.CountAsync());
        }
        Assert.False(OrderListQuery.TryApplyStatus(scoped, "Cancelled", Now, out _));
    }

    [Fact]
    public async Task DonHangGanDay_EmailChiTraVeChoCallerDuocUyQuyen()
    {
        using var holder = NewBooking();
        var db = holder.Context;
        var show = Guid.NewGuid();
        AddOrder(db, show, OrderStatus.Paid, 100_000, Now, email: "buyer@example.com");
        db.SaveChanges();

        var query = new OrganizerOrderQueries(db);
        var withoutEmail = Assert.Single(await query.ListRecentAsync([show], 5, includeBuyerEmail: false));
        var withEmail = Assert.Single(await query.ListRecentAsync([show], 5, includeBuyerEmail: true));

        Assert.Equal(show, withoutEmail.ShowId);
        Assert.Null(withoutEmail.BuyerEmail);
        Assert.Equal("buyer@example.com", withEmail.BuyerEmail);
        Assert.Null(withEmail.ShowStartAt); // historical orders did not all persist a show snapshot
        Assert.NotEqual(Guid.Empty, withoutEmail.OrderId); // internal join key; controller never serializes this record
    }

    [Fact]
    public async Task DanhSachDon_MacDinhKhongTraEmail_NgoiRaCallerBatTat()
    {
        using var holder = NewBooking();
        var db = holder.Context;
        var show = Guid.NewGuid();
        var item = AddOrder(db, show, OrderStatus.Paid, 100_000, Now, email: "an@example.com");
        db.SaveChanges();
        var queries = new OrganizerOrderQueries(db);

        var withoutPii = await queries.ListAsync([show], null, null, null, 1, 20, includeBuyerEmail: false);
        var withPii = await queries.ListAsync([show], null, null, null, 1, 20, includeBuyerEmail: true);

        Assert.Null(Assert.Single(withoutPii.Items).BuyerEmail);
        Assert.Equal("an@example.com", Assert.Single(withPii.Items).BuyerEmail);

        // Bảng đơn hàng (báo cáo) không bao giờ lộ email; chỉ endpoint người tham dự mới bật.
        var buyers = await queries.GetBuyersByOrderItemIdsAsync([item], includeBuyerEmail: false);
        Assert.Null(buyers[item].BuyerEmail);
    }

    [Fact]
    public async Task Buyer_TheoOrderItem_DichDungVaKhongLoPII()
    {
        using var holder = NewBooking();
        var db = holder.Context;
        var show = Guid.NewGuid();
        var item = AddOrder(db, show, OrderStatus.Paid, 100_000, Now, email: "an@example.com", name: "An Nguyen");
        db.SaveChanges();

        var buyer = Assert.Single((await new OrganizerOrderQueries(db)
            .GetBuyersByOrderItemIdsAsync([item], includeBuyerEmail: true)).Values);

        Assert.Equal(item, buyer.OrderItemId);
        Assert.Equal(show, buyer.ShowId);
        Assert.Equal("an@example.com", buyer.BuyerEmail);
        // Tên/điện thoại nằm trên Order nhưng KHÔNG được chuyển vào DTO này.
        Assert.DoesNotContain("An Nguyen", string.Join('|', buyer.GetType().GetProperties().Select(p => p.Name)));
    }

    // ============================================================
    // Hoàn tiền (Payment) — chỉ khi provider đã xác nhận
    // ============================================================

    [Fact]
    public async Task HoanTien_ChiTruKhiAttemptDaRefunded()
    {
        using var holder = NewPayment();
        var db = holder.Context;
        var refunded = Guid.NewGuid();
        var pendingRefund = Guid.NewGuid();
        var justPaid = Guid.NewGuid();
        var unreconciled = Guid.NewGuid();
        AddAttempt(db, refunded, PaymentStatus.Refunded, 100_000);
        // Đã yêu cầu hoàn nhưng chưa chắc tiền về: chưa được trừ khỏi doanh thu thực.
        AddAttempt(db, pendingRefund, PaymentStatus.Pending, 100_000);
        AddAttempt(db, justPaid, PaymentStatus.Paid, 100_000);
        AddAttempt(db, unreconciled, PaymentStatus.UnknownPendingReconciliation, 100_000);
        db.SaveChanges();

        var byOrder = await new OrganizerRefundQueries(db)
            .GetRefundedAmountMinorByOrderAsync([refunded, pendingRefund, justPaid, unreconciled]);

        Assert.Equal(100_000, Assert.Single(byOrder.Values));
        Assert.True(byOrder.ContainsKey(refunded));
    }

    [Fact]
    public async Task HoanTien_MotDonNhieuAttempt_CongTatCaNhungKhongCongTrungMotAttempt()
    {
        using var holder = NewPayment();
        var db = holder.Context;
        var order = Guid.NewGuid();
        AddAttempt(db, order, PaymentStatus.Paid, 100_000);
        AddAttempt(db, order, PaymentStatus.Refunded, 100_000);
        AddAttempt(db, order, PaymentStatus.Refunded, 100_000);
        db.SaveChanges();

        var byOrder = await new OrganizerRefundQueries(db).GetRefundedAmountMinorByOrderAsync([order]);

        Assert.Equal(200_000, byOrder[order]);
    }

    [Fact]
    public async Task HoanTien_KhongQuaDonKhongThuocSuKien()
    {
        using var holder = NewPayment();
        var db = holder.Context;
        var mine = Guid.NewGuid();
        var other = Guid.NewGuid();
        AddAttempt(db, mine, PaymentStatus.Refunded, 100_000);
        AddAttempt(db, other, PaymentStatus.Refunded, 900_000);
        db.SaveChanges();

        var byOrder = await new OrganizerRefundQueries(db).GetRefundedAmountMinorByOrderAsync([mine]);

        Assert.Equal(100_000, byOrder[mine]);
        Assert.False(byOrder.ContainsKey(other));
    }

    [Fact]
    public async Task PaymentProvider_ChiTraVeProviderCuaAttemptDaThuTienVaDungOrderScope()
    {
        using var holder = NewPayment();
        var db = holder.Context;
        var mine = Guid.NewGuid();
        var outside = Guid.NewGuid();
        AddAttempt(db, mine, PaymentStatus.Paid, 100_000);
        AddAttempt(db, outside, PaymentStatus.Paid, 900_000);
        db.SaveChanges();

        var providers = await new OrganizerRefundQueries(db).GetProviderByOrderIdsAsync([mine]);

        Assert.Equal("VNPay", providers[mine]);
        Assert.False(providers.ContainsKey(outside));
    }

    // ============================================================
    // Check-in (Admission) — nguồn duy nhất của "đã vào cổng"
    // ============================================================

    [Fact]
    public async Task CheckIn_DemVaGioDauCuoiTheoShow()
    {
        using var holder = NewAdmission();
        var db = holder.Context;
        var showA = Guid.NewGuid();
        var showB = Guid.NewGuid();
        AddCheckIn(db, showA, Now.AddHours(-2));
        AddCheckIn(db, showA, Now.AddHours(-1));
        AddCheckIn(db, showB, Now.AddHours(-3));
        db.SaveChanges();

        var totals = await new OrganizerCheckInQueries(db).GetTotalsAsync([showA, showB]);

        Assert.Equal(3, totals.CheckedInCount);
        var a = totals.ByShow.Single(s => s.ShowId == showA);
        Assert.Equal(2, a.CheckedInCount);
        Assert.Equal(Now.AddHours(-2).ToUniversalTime(), a.FirstCheckedInAt);
        Assert.Equal(Now.AddHours(-1).ToUniversalTime(), a.LastCheckedInAt);
    }

    [Fact]
    public async Task CheckIn_ShowNgoiScopeKhongDuocTinh()
    {
        using var holder = NewAdmission();
        var db = holder.Context;
        var mine = Guid.NewGuid();
        AddCheckIn(db, mine, Now);
        AddCheckIn(db, Guid.NewGuid(), Now);
        db.SaveChanges();

        Assert.Equal(1, (await new OrganizerCheckInQueries(db).GetTotalsAsync([mine])).CheckedInCount);
    }

    [Fact]
    public async Task CheckIn_GanNhanChoDungTrangVe()
    {
        using var holder = NewAdmission();
        var db = holder.Context;
        var admitted = Guid.NewGuid();
        var notAdmitted = Guid.NewGuid();
        AddCheckIn(db, Guid.NewGuid(), Now, ticketId: admitted);
        db.SaveChanges();

        var accepted = await new OrganizerCheckInQueries(db).GetAcceptedTicketIdsAsync([admitted, notAdmitted]);

        Assert.Contains(admitted, accepted);
        Assert.DoesNotContain(notAdmitted, accepted);
    }

    [Fact]
    public async Task CheckInOperations_TongHopCongNhanVienTheoGioVaAudit7Ngay()
    {
        using var holder = NewAdmission();
        var db = holder.Context;
        var show = Guid.NewGuid();
        var gateId = Guid.NewGuid();
        var staffId = Guid.NewGuid();
        var otherStaffId = Guid.NewGuid();
        db.Gates.Add(new Gate
        {
            Id = gateId, ShowId = show, Code = "A", Name = "Cổng A", Status = GateStatus.Active,
            CreatedBy = Guid.NewGuid(), CreatedAt = Now.AddDays(-1), UpdatedAt = Now,
        });
        db.Assignments.Add(new CheckInAssignment
        {
            Id = Guid.NewGuid(), StaffUserId = staffId, ShowId = show, GateId = gateId,
            OrganizationId = Guid.NewGuid(), GrantedBy = Guid.NewGuid(), ValidFrom = Now.AddHours(-1),
            CreatedAt = Now.AddHours(-1), UpdatedAt = Now,
        });
        db.CheckIns.Add(new CheckIn
        {
            Id = Guid.NewGuid(), TicketId = Guid.NewGuid(), ShowId = show, GateId = gateId,
            StaffUserId = staffId, Outcome = CheckInOutcome.Accepted, CheckedInAt = Now.AddMinutes(-30),
        });
        db.CheckIns.Add(new CheckIn
        {
            Id = Guid.NewGuid(), TicketId = Guid.NewGuid(), ShowId = show, GateId = gateId,
            StaffUserId = otherStaffId, Outcome = CheckInOutcome.Accepted, CheckedInAt = Now.AddHours(-25),
        });
        db.ScanAttempts.Add(new ScanAttempt
        {
            Id = Guid.NewGuid(), ShowId = show, GateId = gateId, StaffUserId = staffId,
            Outcome = nameof(CheckInResultCode.AlreadyUsed), TokenFingerprint = "fingerprint", AttemptedAt = Now.AddMinutes(-5),
        });
        db.ScanAttempts.Add(new ScanAttempt
        {
            Id = Guid.NewGuid(), ShowId = show, GateId = gateId, StaffUserId = otherStaffId,
            Outcome = nameof(CheckInResultCode.Accepted), TokenFingerprint = "accepted", AttemptedAt = Now.AddMinutes(-4),
        });
        db.ScanAttempts.Add(new ScanAttempt
        {
            Id = Guid.NewGuid(), ShowId = show, GateId = gateId, StaffUserId = otherStaffId,
            Outcome = nameof(CheckInResultCode.InvalidToken), TokenFingerprint = "invalid", AttemptedAt = Now.AddMinutes(-3),
        });
        db.ScanAttempts.Add(new ScanAttempt
        {
            Id = Guid.NewGuid(), ShowId = Guid.NewGuid(), GateId = Guid.NewGuid(), StaffUserId = Guid.NewGuid(),
            Outcome = nameof(CheckInResultCode.InvalidToken), TokenFingerprint = "outside", AttemptedAt = Now.AddMinutes(-5),
        });
        db.SaveChanges();

        var result = await new OrganizerCheckInQueries(db).GetOperationsSummaryAsync([show], Now);

        Assert.Equal(1, result.ConfiguredGateCount);
        Assert.Equal(1, result.ActiveGateCount);
        Assert.Equal(1, result.AssignedStaffCount);
        Assert.Equal(1, result.FailedScansLast7Days);
        Assert.Equal(1, result.DuplicateScansLast7Days);
        Assert.Equal(2, Assert.Single(result.ByGate).CheckedInCount);
        Assert.Equal(1, Assert.Single(result.ByHourLast24Hours).CheckedInCount);
        Assert.Equal(2, result.ByStaff.Count);
        Assert.Equal(2, result.ByStaff.Sum(x => x.CheckedInCount));
        Assert.Equal(3, result.ByOutcomeLast7Days.Sum(x => x.ScanCount));
        Assert.Contains(result.ByOutcomeLast7Days, x => x.Outcome == nameof(CheckInResultCode.InvalidToken) && x.ScanCount == 1);
    }

    // ============================================================
    // Helpers
    // ============================================================

    private static TestDb<TicketingDbContext> NewTicketing() => new();

    private static TestDb<BookingDbContext> NewBooking() => new();

    private static TestDb<PaymentDbContext> NewPayment() => new();

    private static TestDb<AdmissionDbContext> NewAdmission() => new();

    private static TestDb<InventoryDbContext> NewInventory() => new();

    private static void AddInventoryUnit(
        InventoryDbContext db, Guid showId, Guid ticketTypeId, InventoryUnitStatus status)
    {
        var held = status == InventoryUnitStatus.Held;
        db.InventoryUnits.Add(new InventoryUnit
        {
            Id = Guid.NewGuid(), ShowId = showId, TicketTypeId = ticketTypeId,
            SeatDefinitionId = Guid.NewGuid(), RowLabel = "A", SeatNumber = Guid.NewGuid().ToString("N"),
            Status = status,
            ActiveHoldId = held ? Guid.NewGuid() : null,
            HoldExpiresAt = held ? Now.AddMinutes(5) : null,
        });
    }

    /// <summary>
    /// Vé sinh ra từ một dòng order đã trả tiền nên mang <c>OrderItemId</c>; dòng order thật
    /// nằm ở Booking và không được tạo ở đây — endpoint người tham dự chỉ cần id đó để tra
    /// buyer, không cần đọc nội dung dòng.
    /// </summary>
    private static void AddTicket(TicketingDbContext db, Guid showId, TicketStatus status)
    {
        var orderItemId = Guid.NewGuid();
        db.Tickets.Add(new Ticket
        {
            Id = Guid.NewGuid(),
            OrderItemId = orderItemId,
            Ordinal = 1,
            ShowId = showId,
            ActorId = Guid.NewGuid(),
            TokenVersion = 1,
            Status = status,
            CreatedAt = Now,
            RevokedAt = status == TicketStatus.Revoked ? Now : null,
            RevokeReason = status == TicketStatus.Revoked ? "payment_refunded" : null,
        });
    }

    /// <param name="items">Danh sách (ticketTypeId, unitPriceMinor, quantity).</param>
    /// <returns>Id của OrderItem đầu tiên — cần cho test tra buyer theo vé.</returns>
    private static Guid AddOrder(
        BookingDbContext db, Guid showId, OrderStatus status, long amountMinor, DateTime? paidAt = null,
        IReadOnlyList<(Guid TicketTypeId, long UnitPriceMinor, int Quantity)>? items = null,
        string? email = null, string? name = null, string? phone = null)
    {
        var hold = new Hold
        {
            Id = Guid.NewGuid(),
            ShowId = showId,
            ActorId = Guid.NewGuid(),
            Status = HoldStatus.Converted,
            ExpiresAt = Now.AddMinutes(15),
            CreatedAt = Now,
        };
        var order = new Order
        {
            Id = Guid.NewGuid(),
            HoldId = hold.Id,
            ActorId = hold.ActorId,
            Status = status,
            AmountMinor = amountMinor,
            Currency = "VND",
            TicketSubtotalMinor = amountMinor,
            PlatformFeeMinor = 0,
            PlatformFeeRefundedMinor = 0,
            VatOnFeeMinor = 0,
            BuyerTotalMinor = amountMinor,
            FeeBearer = nameof(FeeBearer.Organizer),
            FeePolicyId = Guid.Parse("a4f13f63-8128-4cbe-a3df-4cb173ff1c20"),
            FeePolicyVersion = 0,
            ExpiresAt = hold.ExpiresAt,
            // PaidAt chỉ tồn tại khi đơn thực sự được trả — nhờ vậy PendingPayment/
            // Expired/Cancelled không lọt vào bất kỳ khoảng thời gian nào một cách tình cờ.
            PaidAt = status is OrderStatus.Paid or OrderStatus.LateSuccessRefundPending ? paidAt ?? Now : null,
            CreatedAt = Now,
            // Order mới luôn đủ 6 giá trị buyer/consent — DB có CHECK chốt điều đó.
            // Test nào cần PII cụ thể thì truyền vào; mặc định dùng dữ liệu giả trung tính.
            BuyerFullName = name ?? "Khách hàng",
            BuyerEmail = email ?? "buyer@example.com",
            BuyerPhone = phone ?? "0900000000",
            TermsAccepted = true,
            TermsVersion = "2026-01-01",
            TermsAcceptedAt = Now,
            Hold = hold,
        };

        foreach (var (ticketTypeId, unitPriceMinor, quantity) in items ?? [(Guid.NewGuid(), amountMinor, 1)])
        {
            order.Items.Add(new OrderItem
            {
                Id = Guid.NewGuid(),
                OrderId = order.Id,
                TicketTypeId = ticketTypeId,
                UnitPriceMinor = unitPriceMinor,
                Quantity = quantity,
            });
        }

        db.Orders.Add(order);
        return order.Items.First().Id;
    }

    private static void AddAttempt(PaymentDbContext db, Guid orderId, PaymentStatus status, long amountMinor) =>
        db.PaymentAttempts.Add(new PaymentAttempt
        {
            Id = Guid.NewGuid(),
            OrderId = orderId,
            ActorId = Guid.NewGuid(),
            IdempotencyKey = Guid.NewGuid().ToString("N"),
            ProviderReference = Guid.NewGuid().ToString("N"),
            AmountMinor = amountMinor,
            Currency = "VND",
            Status = status,
            ExpiresAt = Now.AddMinutes(15),
            CreatedAt = Now,
            PaidAt = status is PaymentStatus.Paid or PaymentStatus.Refunded ? Now : null,
            RefundedAt = status == PaymentStatus.Refunded ? Now : null,
        });

    private static void AddCheckIn(AdmissionDbContext db, Guid showId, DateTime at, Guid? ticketId = null)
    {
        var id = ticketId ?? Guid.NewGuid();
        db.CheckIns.Add(new CheckIn
        {
            Id = Guid.NewGuid(),
            TicketId = id,
            ShowId = showId,
            GateId = Guid.NewGuid(),
            StaffUserId = Guid.NewGuid(),
            Outcome = CheckInOutcome.Accepted,
            CheckedInAt = at,
        });
    }
}
