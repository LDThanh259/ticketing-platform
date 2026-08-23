using Microsoft.EntityFrameworkCore;
using Ticketing.Inventory.Domain;
using Ticketing.Inventory.Domain.Enums;

namespace Ticketing.Inventory.Infrastructure.Persistence;

public sealed class InventoryDbContext : DbContext
{
    public InventoryDbContext(DbContextOptions<InventoryDbContext> options) : base(options) { }

    public DbSet<InventoryUnit> InventoryUnits => Set<InventoryUnit>();
    public DbSet<InventoryBucket> InventoryBuckets => Set<InventoryBucket>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<InventoryUnit>(e =>
        {
            e.ToTable("inventory_units");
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
                t.HasCheckConstraint("chk_bucket_capacity", "\"HeldQuantity\" + \"SoldQuantity\" <= \"SellableCapacity\""));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.ShowId).IsRequired();
            e.Property(x => x.TicketTypeId).IsRequired();
            e.Property(x => x.SellableCapacity).IsRequired();
            e.Property(x => x.SoldQuantity).IsRequired();
            e.Property(x => x.HeldQuantity).IsRequired();

            e.HasIndex(x => x.TicketTypeId).IsUnique();
        });
    }
}
