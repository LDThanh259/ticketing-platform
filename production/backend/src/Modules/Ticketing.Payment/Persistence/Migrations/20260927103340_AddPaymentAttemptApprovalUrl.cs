using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Payment.Persistence.Migrations
{
    /// <summary>
    /// Lưu approval URL của PayPal trên payment_attempts.
    ///
    /// Vì sao cột này tồn tại: PayPal chỉ trả `links[rel=approve]` trong RESPONSE tạo order.
    /// Không có API nào dựng lại được link đó một cách bảo đảm, nên nếu không lưu thì buyer
    /// không thể tiếp tục approval sau khi request bị retry hoặc quay lại checkout (lúc đó
    /// frontend sinh Idempotency-Key mới).
    ///
    /// Quyết định về dữ liệu cũ: cột NULLABLE, không default. Attempt đã tồn tại trước đây
    /// giữ nguyên NULL = "hệ thống chưa lưu approval URL", KHÔNG phải "approval URL hỏng".
    /// Endpoint đọc URL xử lý NULL này bằng 409 `approval_url_unavailable` — không bịa URL,
    /// không đánh Paid.
    ///
    /// Áp dụng: chỉ ADD COLUMN nullable nên PostgreSQL không rewrite bảng, không cần
    /// ACCESS EXCLUSIVE lâu. Nên chạy được trực tiếp trên môi trường đang phục vụ mà không
    /// cần bảng tạm; binary cũ vẫn chạy được sau khi áp (cột thừa không ảnh hưởng).
    ///
    /// Rollback: Down xoá cột — approval URL đã lưu sẽ mất và buyer mất đường tiếp tục
    /// approval cho các attempt Pending. Ưu tiên rollback binary giữ schema additive.
    /// </summary>
    public partial class AddPaymentAttemptApprovalUrl : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ProviderApprovalUrl",
                table: "payment_attempts",
                type: "character varying(2048)",
                maxLength: 2048,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ProviderApprovalUrl",
                table: "payment_attempts");
        }
    }
}
