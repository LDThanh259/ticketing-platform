using Microsoft.EntityFrameworkCore;
using Ticketing.MapDefinition.Domain;

namespace Ticketing.MapDefinition.Infrastructure.Persistence;

public sealed class MapDefinitionDbContext : DbContext
{
    public MapDefinitionDbContext(DbContextOptions<MapDefinitionDbContext> options) : base(options) { }

    public DbSet<Section> Sections => Set<Section>();
    public DbSet<Row> Rows => Set<Row>();
    public DbSet<SeatDefinition> SeatDefinitions => Set<SeatDefinition>();
    public DbSet<VenueMapImage> VenueMapImages => Set<VenueMapImage>();
    public DbSet<MapVersion> MapVersions => Set<MapVersion>();
    public DbSet<VenueMapRevision> VenueMapRevisions => Set<VenueMapRevision>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Section>(e =>
        {
            e.ToTable("map_sections", t =>
                t.HasCheckConstraint("chk_section_type_capacity",
                    "(\"Type\" = 'Ga' AND \"GaCapacity\" IS NOT NULL) OR " +
                    "(\"Type\" = 'Seated' AND \"GaCapacity\" IS NULL)"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.CatalogVenueId).IsRequired();
            e.Property(x => x.Name).IsRequired().HasMaxLength(200);
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.PolygonPointsJson).HasColumnType("jsonb");
            e.Property(x => x.Color).HasMaxLength(32);
            e.Property(x => x.GaCapacity);

            e.HasIndex(x => x.CatalogVenueId);
        });

        modelBuilder.Entity<Row>(e =>
        {
            e.ToTable("map_rows");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.SectionId).IsRequired();
            e.Property(x => x.RowLabel).IsRequired().HasMaxLength(50);
            e.Property(x => x.DisplayOrder).IsRequired();
            e.HasIndex(x => new { x.SectionId, x.RowLabel }).IsUnique();
        });

        modelBuilder.Entity<SeatDefinition>(e =>
        {
            e.ToTable("map_seat_definitions");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.RowId).IsRequired();
            e.Property(x => x.SeatNumber).IsRequired().HasMaxLength(50);
            e.Property(x => x.PositionX).HasPrecision(18, 4);
            e.Property(x => x.PositionY).HasPrecision(18, 4);
            e.Property(x => x.IsActive).IsRequired();
            e.HasIndex(x => new { x.RowId, x.SeatNumber }).IsUnique();
            e.HasIndex(x => x.IsActive).HasFilter("\"IsActive\" = true");
        });

        modelBuilder.Entity<VenueMapImage>(e =>
        {
            e.ToTable("map_venue_images");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.CatalogVenueId).IsRequired();
            e.Property(x => x.MapImageUrl).IsRequired().HasMaxLength(1000);
            e.Property(x => x.Rotation).IsRequired();
            e.Property(x => x.CreatedAt).IsRequired();
            e.HasIndex(x => x.CatalogVenueId).IsUnique();
        });

        modelBuilder.Entity<MapVersion>(e =>
        {
            e.ToTable("map_versions");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.CatalogVenueId).IsRequired();
            e.Property(x => x.SourceEventId);
            e.Property(x => x.VersionNumber).IsRequired();
            e.Property(x => x.SchemaVersion).IsRequired();
            e.Property(x => x.SnapshotJson).IsRequired().HasColumnType("jsonb");
            e.Property(x => x.CreatedAt).IsRequired();
            e.HasIndex(x => new { x.CatalogVenueId, x.VersionNumber }).IsUnique();
            e.HasIndex(x => x.SourceEventId);
        });

        modelBuilder.Entity<VenueMapRevision>(e =>
        {
            e.ToTable("map_venue_revisions");
            e.HasKey(x => x.CatalogVenueId);
            e.Property(x => x.CatalogVenueId).ValueGeneratedNever();
            e.Property(x => x.Version).IsConcurrencyToken();
            e.Property(x => x.UpdatedAt).IsRequired();
        });
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        GuardMapVersionImmutability();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        GuardMapVersionImmutability();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    // ponytail: application-level guard; raw SQL/DB-role bypass is a deployment gate.
    private void GuardMapVersionImmutability()
    {
        if (ChangeTracker.Entries<MapVersion>().Any(entry =>
                entry.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("MapVersion snapshots are immutable.");
    }
}
