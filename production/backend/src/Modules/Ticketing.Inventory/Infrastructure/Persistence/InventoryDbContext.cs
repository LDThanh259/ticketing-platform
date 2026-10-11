using Microsoft.EntityFrameworkCore;
using Ticketing.Inventory.Domain;
using Ticketing.Inventory.Domain.Enums;

namespace Ticketing.Inventory.Infrastructure.Persistence;

public sealed class InventoryDbContext : DbContext
{
    public InventoryDbContext(DbContextOptions<InventoryDbContext> options) : base(options) { }

    public DbSet<InventoryUnit> InventoryUnits => Set<InventoryUnit>();
    public DbSet<InventoryBucket> InventoryBuckets => Set<InventoryBucket>();
    public DbSet<InventoryBucketHold> InventoryBucketHolds => Set<InventoryBucketHold>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<InventoryUnit>(e =>
        {
            e.ToTable("inventory_units", t =>
                t.HasCheckConstraint("chk_inventory_unit_hold_state",
                    "(\"Status\" = 'Held' AND \"ActiveHoldId\" IS NOT NULL AND \"HoldExpiresAt\" IS NOT NULL) OR " +
                    "(\"Status\" <> 'Held' AND \"ActiveHoldId\" IS NULL)"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.ShowId).IsRequired();
            e.Property(x => x.TicketTypeId).IsRequired();
            e.Property(x => x.SeatDefinitionId).IsRequired();
            e.Property(x => x.RowLabel).IsRequired().HasMaxLength(50);
            e.Property(x => x.SeatNumber).IsRequired().HasMaxLength(50);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.ActiveHoldId);
            e.Property(x => x.HoldExpiresAt);
            e.Property(x => x.SoldAt);
            e.Property(x => x.Version).IsConcurrencyToken();

            e.HasIndex(x => new { x.ShowId, x.Status });
            e.HasIndex(x => x.HoldExpiresAt)
                .HasFilter("\"Status\" = 'Held'");
            e.HasIndex(x => new { x.ShowId, x.SeatDefinitionId })
                .IsUnique();
        });

        modelBuilder.Entity<InventoryBucket>(e =>
        {
            e.ToTable("inventory_buckets", t =>
            {
                t.HasCheckConstraint("chk_bucket_capacity", "\"HeldQuantity\" + \"SoldQuantity\" <= \"SellableCapacity\"");
                t.HasCheckConstraint("chk_bucket_nonnegative", "\"HeldQuantity\" >= 0 AND \"SoldQuantity\" >= 0 AND \"SellableCapacity\" >= 0");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.ShowId).IsRequired();
            e.Property(x => x.TicketTypeId).IsRequired();
            e.Property(x => x.SellableCapacity).IsRequired();
            e.Property(x => x.SoldQuantity).IsRequired();
            e.Property(x => x.HeldQuantity).IsRequired();
            e.Property(x => x.Version).IsRequired().HasDefaultValue(0L);

            e.HasIndex(x => x.TicketTypeId).IsUnique();
        });

        // F1-GA fix — track số lượng GA giữ theo hold để sweep hoàn trả chính xác.
        // Partial index (Released = false): sweep chỉ quét phần đang active, index nhỏ.
        // Unique (HoldId, BucketId) WHERE Released = false: chống insert trùng trong
        // cùng hold đang active; cho phép hold lại sau khi row cũ đã released.
        modelBuilder.Entity<InventoryBucketHold>(e =>
        {
            e.ToTable("inventory_bucket_holds", t =>
                t.HasCheckConstraint("chk_bucket_hold_quantity", "\"Quantity\" > 0"));
            e.HasKey(x => x.Id);
            // CTE pairing INSERT không supply Id -> để DB sinh (gen_random_uuid)
            e.Property(x => x.Id).HasDefaultValueSql("gen_random_uuid()");
            e.Property(x => x.Id).ValueGeneratedOnAdd();
            e.Property(x => x.HoldId).IsRequired();
            e.Property(x => x.BucketId).IsRequired();
            e.Property(x => x.Quantity).IsRequired();
            e.Property(x => x.ExpiresAt).IsRequired();
            e.Property(x => x.Released).IsRequired();
            e.Property(x => x.SoldAt);
            e.Property(x => x.CreatedAt).IsRequired().HasDefaultValueSql("now()");

            e.HasIndex(x => new { x.HoldId, x.BucketId })
                .IsUnique()
                .HasFilter("\"Released\" = false");
            e.HasIndex(x => x.ExpiresAt)
                .HasFilter("\"Released\" = false");
            e.HasIndex(x => x.BucketId)
                .HasFilter("\"Released\" = false");
        });
    }
}
