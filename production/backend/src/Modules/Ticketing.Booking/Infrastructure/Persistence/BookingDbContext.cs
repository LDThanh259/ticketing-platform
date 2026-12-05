using Microsoft.EntityFrameworkCore;
using Ticketing.Booking.Domain;

namespace Ticketing.Booking.Infrastructure.Persistence;

public sealed class BookingDbContext : DbContext
{
    public BookingDbContext(DbContextOptions<BookingDbContext> options) : base(options) { }

    public DbSet<Hold> Holds => Set<Hold>();
    public DbSet<HoldItem> HoldItems => Set<HoldItem>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<OrderItemSeatAllocation> OrderItemSeatAllocations => Set<OrderItemSeatAllocation>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();
    public DbSet<FeePolicy> FeePolicies => Set<FeePolicy>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Hold>(e =>
        {
            e.ToTable("holds");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.ShowId).IsRequired();
            e.Property(x => x.ActorId).IsRequired();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.ExpiresAt).IsRequired();
            e.Property(x => x.IdempotencyKey).HasMaxLength(255);
            e.Property(x => x.CreatedAt).IsRequired();
            e.HasIndex(x => x.ExpiresAt)
                .HasFilter("\"Status\" = 'Active'");
            // Booking là module DUY NHẤT biết order → show (Order.HoldId → Hold.ShowId), nên
            // mọi báo cáo doanh thu theo suất của Organizer Center đều lọc qua cột này.
            // Không có index thì mỗi lần mở Tổng quan/Báo cáo đều quét toàn bảng holds.
            e.HasIndex(x => x.ShowId);
            e.HasIndex(x => new { x.ActorId, x.ShowId });
            e.HasIndex(x => new { x.ActorId, x.ShowId, x.ExpiresAt })
                .HasFilter("\"Status\" = 'Active'");
        });

        modelBuilder.Entity<HoldItem>(e =>
        {
            e.ToTable("hold_items", t =>
                t.HasCheckConstraint("chk_hold_item_target",
                    "(\"InventoryUnitId\" IS NOT NULL AND \"BucketId\" IS NULL) OR " +
                    "(\"InventoryUnitId\" IS NULL AND \"BucketId\" IS NOT NULL)"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.HoldId).IsRequired();
            e.Property(x => x.InventoryUnitId);
            e.Property(x => x.BucketId);
            e.Property(x => x.Quantity).IsRequired();

            e.HasOne(x => x.Hold)
                .WithMany(h => h.Items)
                .HasForeignKey(x => x.HoldId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasIndex(x => new { x.HoldId, x.BucketId })
                .IsUnique()
                .HasFilter("\"BucketId\" IS NOT NULL");
            e.HasIndex(x => new { x.HoldId, x.SelectionOrdinal })
                .IsUnique()
                .HasFilter("\"SelectionOrdinal\" IS NOT NULL");
        });

        modelBuilder.Entity<Order>(e =>
        {
            e.ToTable("orders");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.HoldId).IsRequired();
            e.Property(x => x.ActorId).IsRequired();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.AmountMinor).IsRequired();
            e.Property(x => x.Currency).IsRequired().HasMaxLength(10).HasDefaultValue("VND");
            e.Property(x => x.FeeBearer).HasMaxLength(24);
            e.Property(x => x.FeeCalculationParametersJson).HasColumnType("jsonb");
            e.Property(x => x.RefundFeeRulesJson).HasColumnType("jsonb");
            e.Property(x => x.FeeRoundingMode).HasMaxLength(24);
            e.Property(x => x.PayoutStatus).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.PayoutReference).HasMaxLength(200);
            e.Property(x => x.ExpiresAt).IsRequired();
            e.Property(x => x.PaidAt);
            e.Property(x => x.CreatedAt).IsRequired();
            e.Property(x => x.EventName).HasMaxLength(300);
            e.Property(x => x.ShowStartAt);
            e.Property(x => x.VenueName).HasMaxLength(200);
            e.Property(x => x.VenueAddress).HasMaxLength(1000);

            e.Property(x => x.BuyerFullName).HasMaxLength(200);
            e.Property(x => x.BuyerEmail).HasMaxLength(254);
            e.Property(x => x.BuyerPhone).HasMaxLength(20);
            e.Property(x => x.TermsVersion).HasMaxLength(64);

            // Ràng buộc ở DB, lớp cuối cùng sau validate của handler: chỉ cho hai trạng thái.
            //   (a) dòng lịch sử — tất cả NULL, nghĩa là "chưa ghi nhận"; hoặc
            //   (b) dòng mới — đủ buyer + consent, và TermsAccepted phải TRUE.
            // Cấm trạng thái nửa vời (có buyer nhưng thiếu consent) và cấm TermsAccepted=FALSE
            // vì handler không bao giờ tạo order khi khách chưa chấp thuận.
            //
            // "IS TRUE" chứ không phải "= TRUE": PostgreSQL coi CHECK thỏa khi kết quả
            // KHÔNG phải FALSE, và NULL là "thỏa". Với "= TRUE" mà TermsAccepted IS NULL
            // thì biểu thức cho NULL, cả nhánh (b) lẫn nhánh (a) đều không FALSE nên dòng
            // mang đủ buyer + version + timestamp nhưng consent chưa xác nhận vẫn lọt qua —
            // đúng cái lỗ mà ràng buộc này sinh ra để chặn. "IS TRUE" chỉ trả TRUE khi
            // cột thật sự là TRUE, còn lại trả FALSE => bị chặn.
            e.ToTable(t =>
            {
                t.HasCheckConstraint("chk_order_amount_nonnegative", "\"AmountMinor\" >= 0");
                t.HasCheckConstraint("chk_order_financial_snapshot", "\"TicketSubtotalMinor\" >= 0 AND \"PlatformFeeMinor\" >= 0 AND \"PlatformFeeRefundedMinor\" >= 0 AND \"PlatformFeeRefundedMinor\" <= \"PlatformFeeMinor\" AND \"VatOnFeeMinor\" >= 0 AND \"BuyerTotalMinor\" >= 0 AND \"FeePolicyVersion\" >= 0 AND \"AmountMinor\" = \"TicketSubtotalMinor\" AND \"FeeBearer\" = 'Organizer' AND \"BuyerTotalMinor\" = \"TicketSubtotalMinor\"");
                t.HasCheckConstraint("chk_order_payout_confirmation", "\"PayoutStatus\" <> 'PayoutConfirmed' OR (\"PayoutReference\" IS NOT NULL AND \"PayoutReference\" <> '' AND \"PayoutConfirmedBy\" IS NOT NULL AND \"PayoutConfirmedAt\" IS NOT NULL)");
                t.HasCheckConstraint("chk_order_status", "\"Status\" IN ('PendingPayment','Paid','Expired','LateSuccessRefundPending','Refunded','RefundPending')");
                t.HasCheckConstraint(
                    "chk_order_buyer_consent",
                    """
                    (("BuyerFullName" IS NULL) AND ("BuyerEmail" IS NULL) AND ("BuyerPhone" IS NULL)
                       AND ("TermsAccepted" IS NULL) AND ("TermsVersion" IS NULL) AND ("TermsAcceptedAt" IS NULL))
                    OR (("BuyerFullName" IS NOT NULL) AND ("BuyerEmail" IS NOT NULL) AND ("BuyerPhone" IS NOT NULL)
                       AND ("TermsVersion" IS NOT NULL) AND ("TermsAcceptedAt" IS NOT NULL) AND ("TermsAccepted" IS TRUE))
                    """.ReplaceLineEndings("\n"));
            });

            e.HasIndex(x => x.HoldId).IsUnique();
            e.HasOne(x => x.Hold)
                .WithMany()
                .HasForeignKey(x => x.HoldId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FeePolicy>()
                .WithMany()
                .HasForeignKey(x => x.FeePolicyId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<FeePolicy>(e =>
        {
            e.ToTable("fee_policies", t =>
            {
                t.HasCheckConstraint("chk_fee_policy_percentage", "\"PercentageRate\" IS NULL OR (\"PercentageRate\" >= 0 AND \"PercentageRate\" <= 100)");
                t.HasCheckConstraint("chk_fee_policy_fixed_nonnegative", "\"FixedPerOrderMinor\" IS NULL OR \"FixedPerOrderMinor\" >= 0");
                t.HasCheckConstraint("chk_fee_policy_min_nonnegative", "\"MinimumFeeMinor\" IS NULL OR \"MinimumFeeMinor\" >= 0");
                t.HasCheckConstraint("chk_fee_policy_max_nonnegative", "\"MaximumFeeMinor\" IS NULL OR \"MaximumFeeMinor\" >= 0");
                t.HasCheckConstraint("chk_fee_policy_vat_rate", "\"VatRate\" IS NULL OR (\"VatRate\" >= 0 AND \"VatRate\" <= 100)");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
            e.Property(x => x.FeeType).HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.RoundingMode).HasConversion<string>().HasMaxLength(24).IsRequired();
            e.Property(x => x.FeeBearer).HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.CurrencyCodesJson).HasColumnType("jsonb").IsRequired();
            e.Property(x => x.RefundFeeRulesJson).HasColumnType("jsonb");
            e.Property(x => x.ChangeNote).HasMaxLength(1000);
            e.HasIndex(x => x.Version).IsUnique();
            e.HasIndex(x => x.Status).IsUnique().HasFilter("\"Status\" = 'Active'");
        });

        modelBuilder.Entity<OrderItem>(e =>
        {
            e.ToTable("order_items", t =>
            {
                t.HasCheckConstraint("chk_order_item_quantity_positive", "\"Quantity\" > 0");
                t.HasCheckConstraint("chk_order_item_unit_price_nonnegative", "\"UnitPriceMinor\" >= 0");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.OrderId).IsRequired();
            e.Property(x => x.TicketTypeId).IsRequired();
            e.Property(x => x.TicketTypeName).HasMaxLength(200);
            e.Property(x => x.UnitPriceMinor).IsRequired();
            e.Property(x => x.Quantity).IsRequired();

            e.HasOne(x => x.Order)
                .WithMany(o => o.Items)
                .HasForeignKey(x => x.OrderId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<OrderItemSeatAllocation>(e =>
        {
            e.ToTable("order_item_seat_allocations", t =>
                t.HasCheckConstraint("chk_seat_allocation_ordinal", "\"TicketOrdinal\" > 0"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.OrderItemId).IsRequired();
            e.Property(x => x.TicketOrdinal).IsRequired();
            e.Property(x => x.InventoryUnitId).IsRequired();
            e.Property(x => x.ShowId).IsRequired();
            e.Property(x => x.MapVersionId);
            e.Property(x => x.ReleasedAt);

            e.HasOne(x => x.OrderItem)
                .WithMany(i => i.SeatAllocations)
                .HasForeignKey(x => x.OrderItemId)
                .OnDelete(DeleteBehavior.Cascade);

            // Historical snapshots can share a seat across expired and replacement orders.
            // Current ownership is serialized by Inventory; tickets retain their seat unique index.
            e.HasIndex(x => new { x.OrderItemId, x.TicketOrdinal }).IsUnique();
            e.HasIndex(x => new { x.OrderItemId, x.InventoryUnitId }).IsUnique();
            e.HasIndex(x => x.InventoryUnitId);
            e.HasIndex(x => new { x.ShowId, x.InventoryUnitId })
                .IsUnique()
                .HasFilter("\"ReleasedAt\" IS NULL")
                .HasDatabaseName("ux_order_item_seat_allocations_active_show_seat");
        });

        modelBuilder.Entity<IdempotencyRecord>(e =>
        {
            e.ToTable("booking_idempotency_records");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Scope).IsRequired().HasMaxLength(100);
            e.Property(x => x.ActorId).IsRequired();
            e.Property(x => x.KeyHash).IsRequired().HasMaxLength(64);
            e.Property(x => x.RequestFingerprint).IsRequired().HasMaxLength(128);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.ResourceId);
            e.Property(x => x.ResponseStatus);
            e.Property(x => x.CreatedAt).IsRequired();
            e.Property(x => x.ExpiresAt).IsRequired();

            e.HasIndex(x => new { x.Scope, x.ActorId, x.KeyHash }).IsUnique();
            e.HasIndex(x => x.ExpiresAt);
        });
    }
}
