using Microsoft.EntityFrameworkCore;
using Ticketing.Admission.Domain;

namespace Ticketing.Admission.Persistence;

/// <summary>
/// Persistence của module Admission (ADMISSION-001..003). Một PostgreSQL dùng chung với các
/// module khác (xem <c>BootstrapPersistenceAsync</c>), nên <c>check_ins</c> đặt FK thật sang
/// <c>tickets</c>: một dòng check-in không thể tồn tại cho một vé không có thật.
///
/// <para><b>Thứ tự migrate bắt buộc:</b> Booking → Ticketing → Admission. Booking tạo
/// <c>order_items</c>, Ticketing tạo <c>tickets</c> mà Admission trỏ tới. Ngược lại thì FK
/// không tạo được. <c>BootstrapPersistenceAsync</c> giữ đúng thứ tự này.</para>
///
/// <para><b>Không có bảng nào của Admission được Ticketing/Booking sở hữu</b> và ngược lại:
/// ranh giới dữ liệu một chiều, đúng D10b.</para>
/// </summary>
public sealed class AdmissionDbContext(DbContextOptions<AdmissionDbContext> options) : DbContext(options)
{
    public DbSet<CheckIn> CheckIns => Set<CheckIn>();

    public DbSet<CheckInIdempotencyRecord> IdempotencyRecords => Set<CheckInIdempotencyRecord>();

    public DbSet<CheckInAssignment> Assignments => Set<CheckInAssignment>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Bảng của Ticketing: chỉ dùng làm principal để sinh FK thật, KHÔNG để migration
        // tạo/nhân bản nó — schema do TicketingDbContext sở hữu (mẫu ExcludeFromMigrations
        // đã dùng cho order_items trong Ticketing).
        modelBuilder.Entity<TicketPrincipal>(e =>
        {
            e.ToTable("tickets", t => t.ExcludeFromMigrations());
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
        });

        modelBuilder.Entity<CheckIn>(e =>
        {
            e.ToTable("check_ins");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.TicketId).IsRequired();
            e.Property(x => x.ShowId).IsRequired();
            e.Property(x => x.GateId).IsRequired();
            e.Property(x => x.StaffUserId).IsRequired();
            e.Property(x => x.SeatLabel).HasMaxLength(32);
            e.Property(x => x.Outcome).HasConversion<string>().HasMaxLength(32).IsRequired();
            e.Property(x => x.CheckedInAt).IsRequired();
            e.Property(x => x.CorrelationId).HasMaxLength(64);

            // Hàng rào cuối cùng chống quét hai lần: DÙ có race giữa hai request, nhiều
            // replica hay retry, PostgreSQL chỉ cho phép một dòng Accepted cho mỗi vé.
            // Bảng chỉ chứa kết quả Accepted nên index này là trùng tuyệt đối.
            e.HasIndex(x => x.TicketId).IsUnique();

            // Đường đọc tương lai (summary D3 / đối soát) và truy vấn theo show+cổng.
            e.HasIndex(x => new { x.ShowId, x.GateId, x.CheckedInAt });
            e.HasIndex(x => new { x.StaffUserId, x.CheckedInAt });

            e.HasOne<TicketPrincipal>()
                .WithMany()
                .HasForeignKey(x => x.TicketId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CheckInIdempotencyRecord>(e =>
        {
            e.ToTable("check_in_idempotency_records");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Scope).HasMaxLength(64).IsRequired();
            e.Property(x => x.KeyHash).HasMaxLength(64).IsRequired();
            e.Property(x => x.Fingerprint).HasMaxLength(64).IsRequired();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
            e.Property(x => x.CreatedAt).IsRequired();

            // Đúng scope D1: (showId, staffActorId, key). Insert trùng ⇒ vi phạm unique ⇒
            // chính là cơ chế "chỉ một winner" khi client retry cùng key.
            e.HasIndex(x => new { x.Scope, x.StaffUserId, x.ShowId, x.KeyHash })
                .IsUnique()
                .HasDatabaseName("ux_check_in_idempotency_Scope_Staff_Show_Key");

            // Job dọn retention (D13, 7 ngày sau completion) quét theo index này.
            e.HasIndex(x => new { x.Status, x.CompletedAt });
        });

        modelBuilder.Entity<CheckInAssignment>(e =>
        {
            e.ToTable("check_in_assignments");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Permission).HasMaxLength(64).IsRequired();
            e.Property(x => x.ValidFrom).IsRequired();
            e.Property(x => x.CreatedAt).IsRequired();
            e.Property(x => x.UpdatedAt).IsRequired();

            // Index phục vụ đúng câu hỏi của mỗi request: staff này có được gán ở
            // (show, gate) nào không, còn hiệu lực không.
            e.HasIndex(x => new { x.StaffUserId, x.ShowId, x.GateId })
                .HasDatabaseName("ix_check_in_assignments_Staff_Show_Gate");
            e.HasIndex(x => new { x.OrganizationId, x.ShowId });
        });
    }
}

/// <summary>
/// Principal của bảng <c>tickets</c> do Ticketing sở hữu — chỉ để sinh FK, không điều khiển
/// vòng đời (Restrict, không cascade).
/// </summary>
public sealed class TicketPrincipal
{
    /// <summary>Id vé (khóa chính của bảng <c>tickets</c>).</summary>
    public Guid Id { get; set; }
}
