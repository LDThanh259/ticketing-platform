using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Ticketing.Media.Domain.Entities;
using Ticketing.Media.Domain.Enums;

namespace Ticketing.Media.Infrastructure.Persistence;

/// <summary>
/// EF Core DbContext riêng cho module Media.
/// Quản lý media assets, variants, upload sessions và uploaded parts.
/// </summary>
public sealed class MediaDbContext : DbContext
{
    public MediaDbContext(DbContextOptions<MediaDbContext> options) : base(options) { }

    public DbSet<MediaAsset> MediaAssets => Set<MediaAsset>();
    public DbSet<MediaVariant> MediaVariants => Set<MediaVariant>();
    public DbSet<MediaUploadSession> UploadSessions => Set<MediaUploadSession>();
    public DbSet<MediaUploadPart> UploadParts => Set<MediaUploadPart>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<MediaAsset>(e =>
        {
            e.ToTable("media_assets");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.OwnerModule).IsRequired().HasMaxLength(64);
            e.Property(x => x.FileName).IsRequired().HasMaxLength(512);
            e.Property(x => x.ContentType).IsRequired().HasMaxLength(128);
            e.Property(x => x.SizeBytes).IsRequired();
            e.Property(x => x.Checksum).HasMaxLength(64);
            e.Property(x => x.FailureReason).HasMaxLength(1000);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.StorageProvider).IsRequired().HasMaxLength(32);
            e.Property(x => x.StorageKey).IsRequired().HasMaxLength(1024);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.Visibility).HasMaxLength(16);
            e.Property(x => x.PublicMapVersionId);
            e.Property(x => x.CreatedOrganizationId);
            e.HasIndex(x => new { x.OwnerModule, x.OwnerEntityId });
            e.HasIndex(x => x.Status);
        });

        modelBuilder.Entity<MediaVariant>(e =>
        {
            e.ToTable("media_variants");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.MediaAssetId).IsRequired();
            e.Property(x => x.VariantType).HasConversion<string>().HasMaxLength(48);
            e.Property(x => x.StorageKey).IsRequired().HasMaxLength(1024);
            e.Property(x => x.SizeBytes).IsRequired();
            e.HasOne<MediaAsset>()
                .WithMany(a => a.Variants)
                .HasForeignKey(x => x.MediaAssetId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MediaUploadSession>(e =>
        {
            e.ToTable("media_upload_sessions");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.MediaAssetId).IsRequired();
            e.Property(x => x.UploadId).IsRequired().HasMaxLength(1024);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.ChunkSizeBytes).IsRequired();
            e.Property(x => x.TotalParts).IsRequired();
            e.Property(x => x.ExpiresAt).IsRequired();
            e.Property(x => x.CreatedAt).IsRequired();
        });

        modelBuilder.Entity<MediaUploadPart>(e =>
        {
            e.ToTable("media_upload_parts");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.UploadSessionId).IsRequired();
            e.Property(x => x.PartNumber).IsRequired();
            e.Property(x => x.ETag).HasMaxLength(128);
            e.Property(x => x.SizeBytes).IsRequired();
            e.HasIndex(x => new { x.UploadSessionId, x.PartNumber }).IsUnique();

            e.HasOne<MediaUploadSession>()
                .WithMany(s => s.Parts)
                .HasForeignKey(x => x.UploadSessionId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
