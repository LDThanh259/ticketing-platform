using Microsoft.EntityFrameworkCore;
using Ticketing.Ticketing.Domain;

namespace Ticketing.Ticketing.Persistence;

/// <summary>
/// Persistence của module Ticketing. Mỗi module giữ DbContext + migrations riêng nhưng
/// dùng CHUNG một PostgreSQL (xem <c>BootstrapPersistenceAsync</c> trong
/// <c>Ticketing.Api/Program.cs</c>), nên <c>tickets</c> có thể đặt FK thật sang
/// <c>order_items</c> của Booking: một vé không thể tồn tại cho một dòng order không có thật.
///
/// Bảng bám đúng hợp đồng chung (docs/00-tong-quan/hop-dong-chung.md):
/// <c>tickets</c> = id, order_item_id, ordinal, show_id, actor_id, status, token_version,
/// created_at; PK id; FK order_item; unique(order_item_id, ordinal);
/// index(actor_id, created_at) và show_id.
/// D9 (2026-09-30) bổ sung 4 cột ghế nullable + unique lọc trên (show_id, inventory_unit_id).
/// TICKETING-003 (2026-10-02) bổ sung revoked_at, revoke_reason và index (show_id, status)
/// cho truy vấn thống kê theo show.
/// </summary>
public sealed class TicketingDbContext(DbContextOptions<TicketingDbContext> options) : DbContext(options)
{
    public DbSet<Ticket> Tickets => Set<Ticket>();

    public DbSet<TicketQrIssueAudit> TicketQrIssueAudits => Set<TicketQrIssueAudit>();

    public DbSet<TicketIssuanceFailure> TicketIssuanceFailures => Set<TicketIssuanceFailure>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OrderItemLink>(e =>
        {
            // Bảng của Booking: chỉ dùng làm principal để sinh FK thật, KHÔNG để migration
            // tạo/nhân bản nó — schema do BookingDbContext sở hữu.
            e.ToTable("order_items", t => t.ExcludeFromMigrations());
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
        });

        modelBuilder.Entity<Ticket>(e =>
        {
            e.ToTable("tickets", t =>
            {
                // Ordinal là vị trí admission unit trong dòng order: 0 hoặc âm nghĩa là
                // dữ liệu sai, chặn ở DB thay vì chỉ ở handler.
                t.HasCheckConstraint("chk_ticket_ordinal", "\"Ordinal\" > 0");
                t.HasCheckConstraint("chk_ticket_status", "\"Status\" IN ('Issued', 'Revoked')");
                t.HasCheckConstraint("chk_ticket_token_version", "\"TokenVersion\" >= 1");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.OrderItemId).IsRequired();
            e.Property(x => x.Ordinal).IsRequired();
            e.Property(x => x.ShowId).IsRequired();
            e.Property(x => x.EventName).HasMaxLength(300);
            e.Property(x => x.ShowStartAt);
            e.Property(x => x.VenueName).HasMaxLength(200);
            e.Property(x => x.ActorId).IsRequired();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
            e.Property(x => x.TokenVersion).IsRequired();
            e.Property(x => x.QrIssueCount).HasDefaultValue(0L).IsRequired();
            e.Property(x => x.LastQrIssuedAt);
            e.Property(x => x.RevokeReason).HasMaxLength(64);
            e.Property(x => x.CreatedAt).IsRequired();

            // Hàng rào cuối cùng chống vé trùng: hai consumer chạy song song (hoặc nhiều
            // replica) cho cùng order vẫn không ghi được hai vé cho cùng một admission unit.
            e.HasIndex(x => new { x.OrderItemId, x.Ordinal }).IsUnique();

            // Owner scope của GET /api/me/tickets nằm đúng trên index này.
            e.HasIndex(x => new { x.ActorId, x.CreatedAt });
            e.HasIndex(x => x.ShowId);

            // D9 (chốt 2026-09-30): một ghế chỉ được bán cho một vé. Lọc IS NOT NULL để mọi vé GA
            // (cùng giá trị null) không bị coi là trùng nhau. Snapshot được Booking chụp lúc tạo
            // order rồi TicketIssuer chép sang đây — không suy ghế bằng cách sắp xếp id.
            // Revoked tickets no longer own the seat so a refunded seat can be resold.
            e.HasIndex(x => new { x.ShowId, x.InventoryUnitId })
                .IsUnique()
                .HasFilter("\"InventoryUnitId\" IS NOT NULL AND \"Status\" <> 'Revoked'")
                .HasDatabaseName("ux_tickets_ShowId_InventoryUnitId");

            // TICKETING-003: thống kê vé theo show và trạng thái (summary check-in, đối soát
            // vé đã thu hồi). Index chỉ phục vụ đọc — không thay thế ràng buộc nghiệp vụ.
            e.HasIndex(x => new { x.ShowId, x.Status });

            e.HasOne<OrderItemLink>()
                .WithMany()
                .HasForeignKey(x => x.OrderItemId)
                .OnDelete(DeleteBehavior.Restrict);        });

        modelBuilder.Entity<TicketIssuanceFailure>(e =>
        {
            e.ToTable("ticket_issuance_failures");
            e.HasKey(x => x.OrderId);
            e.Property(x => x.OrderId).ValueGeneratedNever();
            e.Property(x => x.AttemptCount).IsRequired();
            e.Property(x => x.LastErrorCode).HasMaxLength(128).IsRequired();
            e.Property(x => x.LastFailedAt).IsRequired();
        });

        modelBuilder.Entity<TicketQrIssueAudit>(e =>
        {
            e.ToTable("ticket_qr_issue_audits");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.TicketId).IsRequired();
            e.Property(x => x.ActorId).IsRequired();
            e.Property(x => x.TokenVersion).IsRequired();
            e.Property(x => x.IssuedAt).IsRequired();
            e.HasOne<Ticket>().WithMany().HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.TicketId, x.IssuedAt });
            e.HasIndex(x => new { x.ActorId, x.IssuedAt });
        });
    }
}
