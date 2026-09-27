using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Ticketing.Persistence.Migrations
{
    /// <summary>
    /// TICKETING-001 — bảng `tickets`. Bám đúng hợp đồng chung
    /// (docs/00-tong-quan/hop-dong-chung.md): id, order_item_id, ordinal, show_id, actor_id,
    /// status, token_version, created_at; PK id; unique(order_item_id, ordinal);
    /// index(actor_id, created_at) và show_id.
    ///
    /// Ba ràng buộc ở đây là hàng rào CHỐNG VÉ TRÙNG, không phải kiểm tra ở tầng application:
    ///   - UNIQUE (order_item_id, ordinal): mỗi admission unit của dòng order chỉ có đúng một vé,
    ///     kể cả khi hai consumer chạy song song hoặc nhiều replica cùng xử lý;
    ///   - FK order_item_id → order_items(id) ON DELETE RESTRICT: không thể phát hành vé cho một
    ///     dòng order không tồn tại, và không xoá được dòng order khi còn vé;
    ///   - CHECK ordinal > 0: ordinal là vị trí admission unit, 0/âm là dữ liệu sai.
    ///
    /// Thứ tự áp dụng: migration này tạo FK sang `order_items`, nên PHẢI chạy SAU migration
    /// của Booking. `BootstrapPersistenceAsync` đã sắp Ticketing ngay sau Booking.
    ///
    /// Rollback: Down chỉ DROP bảng `tickets` — không đụng schema của Booking. Vé đã phát hành
    /// sẽ mất, nên rollback chỉ hợp lệ khi chưa có vé nào thực sự được tạo; sau khi đã phát
    /// hành thì ưu tiên rollback binary giữ schema.
    /// </summary>
    public partial class InitialTicketingSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "tickets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrderItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    Ordinal = table.Column<int>(type: "integer", nullable: false),
                    ShowId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    TokenVersion = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tickets", x => x.Id);
                    table.CheckConstraint("chk_ticket_ordinal", "\"Ordinal\" > 0");
                    table.ForeignKey(
                        name: "FK_tickets_order_items_OrderItemId",
                        column: x => x.OrderItemId,
                        principalTable: "order_items",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_tickets_ActorId_CreatedAt",
                table: "tickets",
                columns: new[] { "ActorId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_tickets_OrderItemId_Ordinal",
                table: "tickets",
                columns: new[] { "OrderItemId", "Ordinal" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_tickets_ShowId",
                table: "tickets",
                column: "ShowId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "tickets");
        }
    }
}
