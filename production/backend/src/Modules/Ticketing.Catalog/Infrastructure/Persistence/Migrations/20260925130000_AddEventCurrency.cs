using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Catalog.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Thêm <c>events.Currency</c> — đơn vị tiền của toàn bộ giá vé của sự kiện.
    ///
    /// <para><b>Tương thích dữ liệu cũ.</b> Cột NOT NULL DEFAULT 'VND' nên PostgreSQL tự gán
    /// 'VND' cho MỌI dòng đang tồn tại ngay trong lệnh ALTER — không cần câu UPDATE riêng và
    /// không dòng nào đọc được NULL. Không có câu nào đụng tới <c>ticket_types.Price</c> hay
    /// bất kỳ amount nào: sự kiện cũ vẫn là VND với đúng giá cũ, tức số tiền không đổi một
    /// đơn vị nào.</para>
    ///
    /// <para><b>Không có CHECK constraint.</b> Danh sách currency hợp lệ thuộc
    /// <c>CurrencyCatalog</c> (Ticketing.Core) và còn có thể mở rộng; nhân bản nó vào DB sẽ
    /// tạo nguồn sự thật thứ hai phải sửa bằng migration mỗi lần thêm loại mới. Ứng dụng
    /// chịu trách nhiệm validate; DB chỉ bảo đảm cột luôn có giá trị.</para>
    ///
    /// <para><b>Default giữ ở cả DB.</b> Khớp với <c>orders.Currency</c> (cũng NOT NULL
    /// DEFAULT 'VND'), nên một INSERT thiếu cột vẫn ra VND thay vì lỗi.</para>
    /// </summary>
    /// <remarks>
    /// Attribute [Migration]/[DbContext] nằm trong file .Designer đi kèm, đúng như các
    /// migration sinh bởi EF trong module này.
    /// </remarks>
    public partial class AddEventCurrency : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Currency",
                table: "events",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "VND");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Currency",
                table: "events");
        }
    }
}
