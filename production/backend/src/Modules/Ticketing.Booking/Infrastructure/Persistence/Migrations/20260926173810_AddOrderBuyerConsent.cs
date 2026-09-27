using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Booking.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Thêm snapshot buyer + bằng chứng chấp thuận điều khoản vào bảng orders.
    ///
    /// Quyết định về dữ liệu cũ: cả 6 cột đều NULLABLE và không có default, nên mọi
    /// order đã tồn tại giữ nguyên NULL. NULL ở đây nghĩa là "hệ thống chưa ghi nhận
    /// buyer/consent", KHÔNG phải "khách từ chối". Không đặt NOT NULL + default ('' hoặc
    /// false) vì sẽ bịa dữ liệu cho hàng nghìn dòng lịch sử và làm sai nghĩa khi đọc lại.
    ///
    /// CHECK constraint chỉ cho hai trạng thái hợp lệ: toàn NULL (dòng lịch sử) hoặc đủ
    /// cả buyer + consent với TermsAccepted = TRUE. Nửa vời không được phép, và
    /// TermsAccepted = FALSE không bao giờ xảy ra vì CreateOrderHandler chặn trước đó.
    ///
    /// Vế consent dùng "TermsAccepted" IS TRUE chứ không phải "= TRUE": PostgreSQL coi
    /// CHECK là thỏa khi kết quả KHÔNG phải FALSE, mà NULL thì không phải FALSE. Nên với
    /// "= TRUE", một dòng đủ buyer + version + timestamp nhưng TermsAccepted NULL sẽ cho
    /// biểu thức NULL và LỌT QUA ràng buộc — tức consent chưa xác nhận vẫn ghi được nếu
    /// có đường ghi khác ngoài handler. "IS TRUE" trả FALSE cho NULL nên bị chặn đúng.
    /// Đã sửa và ghim bằng test trước khi migration được áp dụng ở bất kỳ đâu.
    ///
    /// Áp dụng có kiểm soát: migration chỉ ADD COLUMN (không NOT NULL nên không rewrite
    /// bảng, không cần ACCESS EXCLUSIVE lâu) + ADD CONSTRAINT (validate ngay, nhưng cột
    /// mới NULL nên constraint đúng với mọi dòng cũ nên không quét lâu). Nên chạy được
    /// trực tiếp trên môi trường đang phục vụ mà không cần bảng tạm. Migration này CHƯA
    /// được áp dụng ở bất kỳ môi trường dùng chung/đích nào — việc đó thuộc quy trình
    /// release, xem docs/reports/2026-09-26-BACKEND-booking-buyer-ratelimit-ga.md.
    ///
    /// Rollback: Down xoá 6 cột và constraint — DỮ LIỆU BUYER ĐÃ GHI SẼ MẤT, không
    /// khôi phục được. Chỉ dùng khi thật sự cần gỡ.
    /// </summary>
    public partial class AddOrderBuyerConsent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BuyerEmail",
                table: "orders",
                type: "character varying(254)",
                maxLength: 254,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BuyerFullName",
                table: "orders",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BuyerPhone",
                table: "orders",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "TermsAccepted",
                table: "orders",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "TermsAcceptedAt",
                table: "orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TermsVersion",
                table: "orders",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "chk_order_buyer_consent",
                table: "orders",
                sql: "((\"BuyerFullName\" IS NULL) AND (\"BuyerEmail\" IS NULL) AND (\"BuyerPhone\" IS NULL)\r\n   AND (\"TermsAccepted\" IS NULL) AND (\"TermsVersion\" IS NULL) AND (\"TermsAcceptedAt\" IS NULL))\r\nOR ((\"BuyerFullName\" IS NOT NULL) AND (\"BuyerEmail\" IS NOT NULL) AND (\"BuyerPhone\" IS NOT NULL)\r\n   AND (\"TermsVersion\" IS NOT NULL) AND (\"TermsAcceptedAt\" IS NOT NULL) AND (\"TermsAccepted\" IS TRUE))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "chk_order_buyer_consent",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "BuyerEmail",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "BuyerFullName",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "BuyerPhone",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "TermsAccepted",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "TermsAcceptedAt",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "TermsVersion",
                table: "orders");
        }
    }
}
