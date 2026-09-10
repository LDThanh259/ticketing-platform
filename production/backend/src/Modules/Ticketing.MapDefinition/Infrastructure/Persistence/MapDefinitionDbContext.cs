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
            e.HasIndex(x => x.CatalogVenueId);
        });

        modelBuilder.Entity<MapVersion>(e =>
        {
            e.ToTable("map_versions");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.CatalogVenueId).IsRequired();
            e.Property(x => x.VersionNumber).IsRequired();
            e.Property(x => x.SchemaVersion).IsRequired();
            e.Property(x => x.SnapshotJson).IsRequired().HasColumnType("jsonb");
            e.Property(x => x.CreatedAt).IsRequired();
            e.HasIndex(x => new { x.CatalogVenueId, x.VersionNumber }).IsUnique();
        });
    }
}
