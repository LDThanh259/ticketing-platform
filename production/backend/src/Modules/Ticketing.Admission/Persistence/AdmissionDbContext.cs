using Microsoft.EntityFrameworkCore;
using Ticketing.Admission.Domain;

namespace Ticketing.Admission.Persistence;

/// <summary>
/// Persistence của module Admission (ADMISSION-001..003). Một PostgreSQL dùng chung với các
/// module khác (xem <c>BootstrapPersistenceAsync</c>), nên <c>check_ins</c> đặt FK thật sang
/// <c>tickets</c>: một dòng check-in không thể tồn tại cho một vé không có thật.
///
/// <para><b><c>gates</c> là bảng của Admission</b> và là ranh giới dữ liệu một chiều: Admission
/// hỏi tổ chức sở hữu của show qua contract <c>IShowOrganizationResolver</c> (Catalog
/// implement), chứ không đọc DbContext của Catalog. Ngược lại, gate KHÔNG nhân bản
/// <c>OrganizationId</c> — nó thuộc đúng một show, và show là thứ dẫn tới tổ chức.</para>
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

    public DbSet<ScanAttempt> ScanAttempts => Set<ScanAttempt>();

    public DbSet<CheckInIdempotencyRecord> IdempotencyRecords => Set<CheckInIdempotencyRecord>();

    public DbSet<CheckInAssignment> Assignments => Set<CheckInAssignment>();

    public DbSet<Gate> Gates => Set<Gate>();

    public DbSet<OfflineCheckInBundle> OfflineCheckInBundles => Set<OfflineCheckInBundle>();

    public DbSet<OfflineCheckInBundleTicket> OfflineCheckInBundleTickets => Set<OfflineCheckInBundleTicket>();

    public DbSet<OfflineCheckInEvent> OfflineCheckInEvents => Set<OfflineCheckInEvent>();

    public DbSet<OfflineRevokedAdmission> OfflineRevokedAdmissions => Set<OfflineRevokedAdmission>();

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
            // Chỉ check-in thủ công được phép không có cổng; QR và offline luôn đi qua một cổng.
            e.ToTable("check_ins", t => t.HasCheckConstraint(
                "ck_check_ins_gate_required_unless_manual",
                "\"Method\" = 'Manual' OR \"GateId\" IS NOT NULL"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.TicketId).IsRequired();
            e.Property(x => x.ShowId).IsRequired();
            e.Property(x => x.GateId);
            e.Property(x => x.Method).HasConversion<string>().HasMaxLength(16)
                .HasDefaultValue(CheckInMethod.Qr).IsRequired();
            e.Property(x => x.StaffUserId).IsRequired();
            e.Property(x => x.SeatLabel).HasMaxLength(32);
            e.Property(x => x.Outcome).HasConversion<string>().HasMaxLength(32).IsRequired();
            e.Property(x => x.CheckedInAt).IsRequired();
            e.Property(x => x.CorrelationId).HasMaxLength(64);
            e.Property(x => x.SourceEventId);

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

            // Ràng buộc cứng "cổng phải thuộc đúng show" (đóng khoảng trống cổng ở mục 12.1).
            // FK composite trên (GateId, ShowId): một dòng check-in không thể trỏ tới cổng của
            // show khác, kể cả khi ai đó sửa trực tiếp DB. Restrict vì cổng đã có lịch sử là
            // dữ liệu đối soát — không xoá được.
            e.HasOne<Gate>()
                .WithMany()
                .HasForeignKey(x => new { x.GateId, x.ShowId })
                .HasPrincipalKey(x => new { x.Id, x.ShowId })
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

        modelBuilder.Entity<ScanAttempt>(e =>
        {
            e.ToTable("scan_attempts");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Outcome).HasMaxLength(40).IsRequired();
            e.Property(x => x.TokenFingerprint).HasMaxLength(64).IsRequired();
            e.Property(x => x.DeviceId).HasMaxLength(128);
            e.Property(x => x.ClientIp).HasMaxLength(64);
            e.Property(x => x.CorrelationId).HasMaxLength(64);
            e.Property(x => x.AttemptedAt).IsRequired();
            e.HasIndex(x => new { x.TicketId, x.AttemptedAt });
            e.HasIndex(x => x.AttemptedAt);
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
                .IsUnique()
                .HasFilter("\"RevokedAt\" IS NULL")
                .HasDatabaseName("ux_check_in_assignments_active_staff_show_gate");
            e.HasIndex(x => new { x.OrganizationId, x.ShowId });
            // Thu hồi một lần tham gia sự kiện phải tìm nhanh mọi ca trỏ tới nó, kể cả ca đã đóng
            // (giữ mốc thu hồi sớm nhất), nên không lọc theo RevokedAt.
            e.HasIndex(x => x.EventMemberId)
                .HasFilter("\"EventMemberId\" IS NOT NULL")
                .HasDatabaseName("ix_check_in_assignments_event_member");

            // Cùng ràng buộc composite với check_ins: phân công cũng không được trỏ tới cổng
            // của show khác. Nếu chỉ kiểm ở handler thì một script sửa dữ liệu (hoặc một module
            // khác) vẫn lách qua được; FK thì không.
            e.HasOne<Gate>()
                .WithMany()
                .HasForeignKey(x => new { x.GateId, x.ShowId })
                .HasPrincipalKey(x => new { x.Id, x.ShowId })
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Gate>(e =>
        {
            e.ToTable("gates");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.ShowId).IsRequired();
            e.Property(x => x.Code).HasMaxLength(64).IsRequired();
            e.Property(x => x.Name).HasMaxLength(128).IsRequired();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
            e.Property(x => x.CreatedBy).IsRequired();
            e.Property(x => x.CreatedAt).IsRequired();
            e.Property(x => x.UpdatedAt).IsRequired();

            // Không trùng mã cổng trong CÙNG một show. Cùng mã ở hai show khác nhau là hợp lệ:
            // danh tính của cổng là (ShowId, Code) chứ không phải Code — mỗi suất diễn có bố trí
            // cổng riêng, và "Cổng A" của suất mai không liên quan gì tới suất tối nay.
            e.HasIndex(x => new { x.ShowId, x.Code })
                .IsUnique()
                .HasDatabaseName("ux_gates_ShowId_Code");

            // Liệt kê cổng của một show theo trạng thái (màn hình vận hành cổng).
            e.HasIndex(x => new { x.ShowId, x.Status });
        });

        modelBuilder.Entity<OfflineCheckInBundle>(e =>
        {
            e.ToTable("offline_check_in_bundles");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.StaffUserId).IsRequired();
            e.Property(x => x.ShowId).IsRequired();
            e.Property(x => x.GateId).IsRequired();
            e.Property(x => x.AssignmentValidFrom).IsRequired();
            e.Property(x => x.IssuedAt).IsRequired();
            e.Property(x => x.ExpiresAt).IsRequired();
            e.HasOne<Gate>()
                .WithMany()
                .HasForeignKey(x => new { x.GateId, x.ShowId })
                .HasPrincipalKey(x => new { x.Id, x.ShowId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.StaffUserId, x.ExpiresAt });
        });

        modelBuilder.Entity<OfflineCheckInBundleTicket>(e =>
        {
            e.ToTable("offline_check_in_bundle_tickets");
            e.HasKey(x => new { x.BundleId, x.TicketId });
            e.Property(x => x.TokenVersion).IsRequired();
            e.Property(x => x.SeatLabel).HasMaxLength(32);
            e.HasOne<OfflineCheckInBundle>()
                .WithMany()
                .HasForeignKey(x => x.BundleId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne<TicketPrincipal>()
                .WithMany()
                .HasForeignKey(x => x.TicketId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.TicketId);
        });

        modelBuilder.Entity<OfflineCheckInEvent>(e =>
        {
            e.ToTable("offline_check_in_events");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Outcome).HasMaxLength(32).IsRequired();
            e.Property(x => x.ScannedAt).IsRequired();
            e.Property(x => x.SyncedAt).IsRequired();
            e.Property(x => x.CheckedInAt);
            e.Property(x => x.Fingerprint).HasMaxLength(64).IsRequired();
            e.Property(x => x.DeviceId).HasMaxLength(128);
            e.Property(x => x.ClockSkewSeconds).IsRequired();
            e.Property(x => x.AssignmentWindowViolation).IsRequired();
            e.Property(x => x.TicketRevokedAtSync).IsRequired();
            e.HasOne<OfflineCheckInBundle>()
                .WithMany()
                .HasForeignKey(x => x.BundleId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<TicketPrincipal>()
                .WithMany()
                .HasForeignKey(x => x.TicketId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Gate>()
                .WithMany()
                .HasForeignKey(x => new { x.GateId, x.ShowId })
                .HasPrincipalKey(x => new { x.Id, x.ShowId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.TicketId, x.ScannedAt });
        });

        modelBuilder.Entity<OfflineRevokedAdmission>(e =>
        {
            e.ToTable("offline_revoked_admissions");
            e.HasKey(x => x.OfflineEventId);
            e.Property(x => x.OfflineEventId).ValueGeneratedNever();
            e.Property(x => x.TicketId).IsRequired();
            e.Property(x => x.ShowId).IsRequired();
            e.Property(x => x.GateId).IsRequired();
            e.Property(x => x.StaffUserId).IsRequired();
            e.Property(x => x.ScannedAt).IsRequired();
            e.Property(x => x.SyncedAt).IsRequired();
            e.HasOne<OfflineCheckInEvent>()
                .WithOne()
                .HasForeignKey<OfflineRevokedAdmission>(x => x.OfflineEventId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.ShowId, x.SyncedAt });
            e.HasIndex(x => new { x.TicketId, x.SyncedAt });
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
