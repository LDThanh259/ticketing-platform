using Microsoft.EntityFrameworkCore;
using Ticketing.Payment.Domain;
using Ticketing.Core.Money;

namespace Ticketing.Payment.Persistence;

public sealed class PaymentDbContext(DbContextOptions<PaymentDbContext> options) : DbContext(options)
{
    public DbSet<PaymentAttempt> PaymentAttempts => Set<PaymentAttempt>();
    public DbSet<ProviderFeeRecord> ProviderFeeRecords => Set<ProviderFeeRecord>();
    public DbSet<PaymentProviderEvent> ProviderEvents => Set<PaymentProviderEvent>();
    public DbSet<PaymentException> PaymentExceptions => Set<PaymentException>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var supportedCurrencies = string.Join(",", CurrencyCatalog.Supported.Select(currency => $"'{currency.Code}'"));
        modelBuilder.Entity<PaymentAttempt>(e =>
        {
            e.ToTable("payment_attempts", t =>
            {
                t.HasCheckConstraint("chk_payment_attempt_amount_positive", "\"AmountMinor\" > 0");
                t.HasCheckConstraint("chk_payment_attempt_currency", $"\"Currency\" IN ({supportedCurrencies})");
                t.HasCheckConstraint("chk_payment_attempt_status", "\"Status\" IN ('Pending','Paid','Expired','Refunded','UnknownPendingReconciliation')");
            });
            e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.IdempotencyKey).HasMaxLength(255).IsRequired();
            e.Property(x => x.Provider).HasMaxLength(32).IsRequired();
            e.Property(x => x.ProviderReference).HasMaxLength(100).IsRequired();
            e.Property(x => x.ProviderRequestId).HasMaxLength(255);
            e.Property(x => x.ProviderTransactionReference).HasMaxLength(100);
            // Approval URL của buyer (PayPal `approve` link có token) — chỉ đọc lại qua
            // endpoint owner-scoped, không bao giờ log.
            e.Property(x => x.ProviderApprovalUrl).HasMaxLength(2048);
            e.Property(x => x.Currency).HasMaxLength(10).IsRequired();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(40).IsConcurrencyToken();
            e.Property(x => x.RefundReason).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.ReconciliationAttempts).IsConcurrencyToken();
            e.Property(x => x.ReconciliationNote).HasMaxLength(500);
            e.HasIndex(x => new { x.ActorId, x.OrderId, x.IdempotencyKey }).IsUnique();
            e.HasIndex(x => x.ProviderReference).IsUnique();
            e.HasIndex(x => new { x.OrderId, x.Status });
            // Đường query của reconciliation worker: provider + trạng thái + lịch chạy kế tiếp.
            e.HasIndex(x => new { x.Provider, x.Status, x.NextReconciliationAt });
            e.HasIndex(x => x.OrderId, "IX_payment_attempts_OrderId_Unresolved")
                .IsUnique()
                .HasDatabaseName("IX_payment_attempts_OrderId_Unresolved")
                .HasFilter("\"Status\" IN ('Pending','UnknownPendingReconciliation')");
            e.HasIndex(x => x.OrderId, "IX_payment_attempts_OrderId_Paid")
                .IsUnique()
                .HasDatabaseName("IX_payment_attempts_OrderId_Paid")
                .HasFilter("\"Status\" = 'Paid'");
        });

        modelBuilder.Entity<ProviderFeeRecord>(e =>
        {
            e.ToTable("provider_fee_records", t =>
            {
                t.HasCheckConstraint("chk_provider_fee_amount_status", "(\"Status\" = 'Unknown' AND \"AmountMinor\" IS NULL) OR (\"Status\" IN ('Reported','Reconciled') AND \"AmountMinor\" IS NOT NULL AND \"AmountMinor\" >= 0 AND \"Source\" IS NOT NULL AND \"Source\" <> '' AND \"ReferenceId\" IS NOT NULL AND \"ReferenceId\" <> '' AND \"ReportedAt\" IS NOT NULL)");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Currency).HasMaxLength(10).IsRequired();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
            e.Property(x => x.Source).HasMaxLength(100);
            e.Property(x => x.ReferenceId).HasMaxLength(200);
            e.HasOne(x => x.PaymentAttempt).WithMany(x => x.ProviderFeeRecords)
                .HasForeignKey(x => x.PaymentAttemptId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.PaymentAttemptId).IsUnique();
            e.HasIndex(x => new { x.Status, x.ReportedAt });
        });
        modelBuilder.Entity<PaymentProviderEvent>(e =>
        {
            e.ToTable("payment_provider_events"); e.HasKey(x => x.Id);
            e.Property(x => x.ProviderEventKey).HasMaxLength(255).IsRequired();
            e.Property(x => x.EventType).HasMaxLength(120);
            e.HasIndex(x => x.ProviderEventKey).IsUnique();
        });
        modelBuilder.Entity<PaymentException>(e =>
        {
            e.ToTable("payment_exceptions", t =>
            {
                t.HasCheckConstraint("chk_payment_exception_amount_nonnegative", "\"AmountMinor\" >= 0");
                t.HasCheckConstraint("chk_payment_exception_actual_amount_nonnegative", "\"ActualAmountMinor\" IS NULL OR \"ActualAmountMinor\" >= 0");
                t.HasCheckConstraint("chk_payment_exception_status", "\"Status\" IN ('Pending','Resolved','Refunded')");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Type).HasMaxLength(80).IsRequired();
            e.Property(x => x.IdempotencyKey).HasMaxLength(255);
            e.Property(x => x.ProviderRequestId).HasMaxLength(255);
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.Property(x => x.ProviderReference).HasMaxLength(100).IsRequired();
            e.Property(x => x.ActualCurrency).HasMaxLength(10);
            e.Property(x => x.Provider).HasMaxLength(32);
            e.Property(x => x.ProviderEventKey).HasMaxLength(255);
            e.Property(x => x.CreatedBy).HasMaxLength(100);
            e.Property(x => x.ProviderRefundReference).HasMaxLength(100);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(40).IsConcurrencyToken();
            e.Property(x => x.RefundReason).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.ReconciliationAttempts).IsConcurrencyToken();
            e.Property(x => x.ReconciliationNote).HasMaxLength(500);
            e.Property(x => x.ManualReviewAcknowledgedBy).HasMaxLength(100);
            e.HasIndex(x => new { x.PaymentAttemptId, x.Type }).IsUnique();
            e.HasIndex(x => new { x.PaymentAttemptId, x.Type, x.IdempotencyKey }).IsUnique();
            e.HasIndex(x => new { x.Type, x.Status, x.CreatedAt });
        });
    }
}
