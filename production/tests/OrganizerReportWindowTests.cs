using Ticketing.Api.Organizer;
using Xunit;

namespace Ticketing.Api.Tests.Organizer;

/// <summary>
/// Khoảng ngày là ranh giới dữ liệu của mọi báo cáo. Giao diện gửi ngày từ
/// <c>&lt;input type="date"&gt;</c> (không kèm offset) nên đây là chỗ dễ sai nhất trong cả
/// tính năng — và sai một ngày thì báo cáo vẫn chạy, chỉ là nói dối.
/// </summary>
public class OrganizerReportWindowTests
{
    [Fact]
    public void NgayKhongOffset_DuocHieuLaUtcKhongPhaiGioMayChu()
    {
        // Đây là giá trị ASP.NET nhận được từ <input type="date">: Kind = Unspecified.
        var input = new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Unspecified);

        var resolved = OrganizerReportWindow.AsUtc(input);

        Assert.NotNull(resolved);
        Assert.Equal(DateTimeKind.Utc, resolved!.Value.Kind);
        // Không được trượt về 30/09 17:00Z như khi máy chủ chạy UTC+7.
        Assert.Equal(new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc), resolved.Value);
    }

    [Fact]
    public void NgayDaLaUtc_GiuNguyen()
    {
        var input = new DateTime(2026, 10, 1, 8, 30, 0, DateTimeKind.Utc);

        Assert.Equal(input, OrganizerReportWindow.AsUtc(input));
    }

    [Fact]
    public void NgayCoOffset_DoiSangUtc()
    {
        var input = new DateTimeOffset(2026, 10, 1, 8, 30, 0, TimeSpan.FromHours(7)).LocalDateTime;

        var resolved = OrganizerReportWindow.AsUtc(input);

        Assert.NotNull(resolved);
        Assert.Equal(DateTimeKind.Utc, resolved!.Value.Kind);
    }

    [Fact]
    public void KhoangRong_VanPhaiDungCaHaiMoc()
    {
        var window = OrganizerReportWindow.Resolve(null, null);

        Assert.Null(window.From);
        Assert.Null(window.ToExclusive);
    }

    [Fact]
    public void To_LaHetNgay_NenMonKetThucLaNgayKeTiep()
    {
        // "tới 01/10" phải bao trọn ngày 01/10, không được cắt tỉa ở 00:00 ngày đó.
        var window = OrganizerReportWindow.Resolve(
            null, new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Unspecified));

        Assert.Equal(new DateTime(2026, 10, 2, 0, 0, 0, DateTimeKind.Utc), window.ToExclusive);
    }

    [Fact]
    public void FromVaTo_MotNgay_ChuaTronMotNgay()
    {
        var from = new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Unspecified);
        var to = new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Unspecified);

        var window = OrganizerReportWindow.Resolve(from, to);

        Assert.Equal(new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc), window.From);
        Assert.Equal(new DateTime(2026, 10, 2, 0, 0, 0, DateTimeKind.Utc), window.ToExclusive);
    }

    [Fact]
    public void FromCoThoiGian_DungNguyenGiaTriUtc()
    {
        var from = new DateTime(2026, 10, 1, 13, 45, 0, DateTimeKind.Unspecified);

        var window = OrganizerReportWindow.Resolve(from, null);

        Assert.Equal(new DateTime(2026, 10, 1, 13, 45, 0, DateTimeKind.Utc), window.From);
        Assert.Null(window.ToExclusive);
    }

    [Fact]
    public void NgayTheoMuiGioSuKien_LaNuaDemDiaPhuongDoiRaUtc()
    {
        // 01/10–02/10 ở Việt Nam (UTC+7) = [30/09 17:00Z, 02/10 17:00Z).
        var window = OrganizerReportWindow.ResolveLocalDays(
            new DateTime(2026, 10, 1), new DateTime(2026, 10, 2), "Asia/Ho_Chi_Minh");

        Assert.Equal(new DateTime(2026, 9, 30, 17, 0, 0, DateTimeKind.Utc), window.From);
        Assert.Equal(new DateTime(2026, 10, 2, 17, 0, 0, DateTimeKind.Utc), window.ToExclusive);
        Assert.Equal("Asia/Ho_Chi_Minh", window.TimeZone);
    }

    [Fact]
    public void NgayTheoMuiGio_CoDst_VanDungNuaDemDiaPhuong()
    {
        // New York đổi giờ ngày 08/03/2026: nửa đêm 08/03 vẫn là EST (UTC-5), ngày 09/03 là EDT (UTC-4).
        var window = OrganizerReportWindow.ResolveLocalDays(
            new DateTime(2026, 3, 8), new DateTime(2026, 3, 8), "America/New_York");

        Assert.Equal(new DateTime(2026, 3, 8, 5, 0, 0, DateTimeKind.Utc), window.From);
        Assert.Equal(new DateTime(2026, 3, 9, 4, 0, 0, DateTimeKind.Utc), window.ToExclusive);
    }
}