using Microsoft.EntityFrameworkCore;
using Ticketing.Catalog.Domain.Entities;
using Ticketing.Catalog.Domain.Enums;

namespace Ticketing.Catalog.Infrastructure.Persistence;

/// <summary>
/// EF Core DbContext riêng cho module Catalog.
/// Quản lý: events, event_categories, event_category_assignments, venues, shows, ticket_types, event_drafts.
/// Schema: public (nhất quán với Media/Identity hiện tại).
/// </summary>
public sealed class CatalogDbContext : DbContext
{
    public CatalogDbContext(DbContextOptions<CatalogDbContext> options) : base(options) { }

    public DbSet<Event> Events => Set<Event>();
    public DbSet<CatalogEventSource> EventSources => Set<CatalogEventSource>();
    public DbSet<EventMember> EventMembers => Set<EventMember>();
    public DbSet<EventMemberRole> EventMemberRoles => Set<EventMemberRole>();
    public DbSet<Venue> Venues => Set<Venue>();
    public DbSet<Show> Shows => Set<Show>();
    public DbSet<TicketType> TicketTypes => Set<TicketType>();
    public DbSet<EventCategory> EventCategories => Set<EventCategory>();
    public DbSet<EventCategoryAssignment> EventCategoryAssignments => Set<EventCategoryAssignment>();
    public DbSet<EventDraft> EventDrafts => Set<EventDraft>();
    public DbSet<ShowMap> ShowMaps => Set<ShowMap>();
    public DbSet<ShowMapImage> ShowMapImages => Set<ShowMapImage>();
    public DbSet<ShowMapSection> ShowMapSections => Set<ShowMapSection>();
    public DbSet<ShowMapSeat> ShowMapSeats => Set<ShowMapSeat>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Event>(e =>
        {
            e.ToTable("events");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.OrganizationId).IsRequired();
            e.Property(x => x.OrganizerId);
            e.Property(x => x.Title).IsRequired().HasMaxLength(300);
            e.Property(x => x.VenueName).HasMaxLength(300);
            e.Property(x => x.VenueProvince).HasMaxLength(100);
            e.Property(x => x.VenueDistrict).HasMaxLength(100);
            e.Property(x => x.VenueWard).HasMaxLength(100);
            e.Property(x => x.VenueAddressDetail).HasMaxLength(500);
            e.Property(x => x.Description).HasMaxLength(4000);
            e.Property(x => x.Category).HasMaxLength(100);
            e.Property(x => x.OrganizerName).HasMaxLength(300);
            e.Property(x => x.OrganizerInfo).HasMaxLength(1000);
            e.Property(x => x.DeliveryMode).HasMaxLength(32);
            e.Property(x => x.RefundPolicy).HasMaxLength(32);
            e.Property(x => x.SupportContactName).HasMaxLength(300);
            e.Property(x => x.SupportContactPhone).HasMaxLength(50);
            e.Property(x => x.SeoKeywords).HasMaxLength(500);
            e.Property(x => x.BankName).HasMaxLength(200);
            e.Property(x => x.BankAccountNumber).HasMaxLength(100);
            e.Property(x => x.BankAccountHolder).HasMaxLength(300);
            e.Property(x => x.BankBranch).HasMaxLength(300);
            e.Property(x => x.Mode).HasConversion<string>().HasMaxLength(32);
            // NOT NULL + USD default cho event mới. Event cũ vẫn giữ giá trị VND đã được
            // gán ở migration AddEventCurrency; migration đổi default không cập nhật dòng cũ.
            e.Property(x => x.Currency).IsRequired().HasMaxLength(10).HasDefaultValue("USD");
            e.Property(x => x.TimeZone).IsRequired().HasMaxLength(64).HasDefaultValue("Asia/Ho_Chi_Minh");
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.IsFeatured).HasDefaultValue(false);
            e.Property(x => x.CancelReason).HasMaxLength(1000);
            e.HasIndex(x => x.OrganizerId);
            e.HasIndex(x => x.OrganizationId);
            e.HasIndex(x => new { x.Status, x.StartAt });
            e.HasIndex(x => new { x.Status, x.IsFeatured, x.StartAt });
            e.HasMany(x => x.CategoryAssignments)
                .WithOne(x => x.Event)
                .HasForeignKey(x => x.EventId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CatalogEventSource>(e =>
        {
            e.ToTable("ticketbox_import_sources", table =>
                table.HasCheckConstraint("CK_ticketbox_import_sources_status",
                "status IN ('unverified', 'partial', 'complete')"));
            e.HasKey(x => new { x.Provider, x.SourceId }).HasName("ticketbox_import_sources_pkey");
            e.Property(x => x.Provider).HasColumnName("provider").IsRequired();
            e.Property(x => x.SourceId).HasColumnName("source_id").IsRequired();
            e.Property(x => x.EventId).HasColumnName("event_id").IsRequired();
            e.Property(x => x.OrganizationId).HasColumnName("organization_id").IsRequired();
            e.Property(x => x.DatasetId).HasColumnName("dataset_id").IsRequired();
            e.Property(x => x.PayloadSha256).HasColumnName("payload_sha256").IsRequired();
            e.Property(x => x.SourceUrl).HasColumnName("source_url").HasMaxLength(2048);
            e.Property(x => x.SourcePayloadJson).HasColumnName("source_payload").HasColumnType("jsonb").IsRequired();
            e.Property(x => x.ResolvedPayloadJson).HasColumnName("resolved_payload").HasColumnType("jsonb").IsRequired();
            e.Property(x => x.EntityManifestJson).HasColumnName("entity_manifest").HasColumnType("jsonb").IsRequired();
            e.Property(x => x.Status).HasColumnName("status").HasMaxLength(16).IsRequired();
            e.Property(x => x.ImportedAt).HasColumnName("imported_at").IsRequired();
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();
            e.Property(x => x.CompletedAt).HasColumnName("completed_at");
            e.Property(x => x.ImportedBy).HasColumnName("imported_by");
            e.HasIndex(x => x.EventId).IsUnique().HasDatabaseName("ticketbox_import_sources_event_id_key");
            e.HasIndex(x => new { x.OrganizationId, x.SourceId }).HasDatabaseName("IX_ticketbox_import_sources_organization_id_source_id");
            e.HasOne(x => x.Event).WithMany().HasForeignKey(x => x.EventId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("ticketbox_import_sources_event_id_fkey");
        });

        modelBuilder.Entity<EventMember>(e =>
        {
            e.ToTable("event_members", table =>
            {
                table.HasCheckConstraint("event_members_source_chk", "source IN ('internal', 'external')");
                table.HasCheckConstraint("event_members_generation_chk",
                    "(source = 'internal' AND organization_membership_generation IS NOT NULL AND organization_membership_generation >= 1) "
                    + "OR (source = 'external' AND organization_membership_generation IS NULL)");
                table.HasCheckConstraint("event_members_revoke_chk", "(revoked_at IS NULL) = (revoke_reason IS NULL)");
                table.HasCheckConstraint("event_members_revoke_reason_chk",
                    $"revoke_reason IS NULL OR revoke_reason IN ({string.Join(", ", EventMemberRevokeReasons.All.Select(reason => $"'{reason}'"))})");
            });
            e.HasKey(x => x.Id).HasName("event_members_pkey");
            e.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            e.Property(x => x.EventId).HasColumnName("event_id").IsRequired();
            e.Property(x => x.UserId).HasColumnName("user_id").IsRequired();
            e.Property(x => x.Source).HasColumnName("source").HasMaxLength(16).IsRequired();
            e.Property(x => x.OrganizationMembershipGeneration).HasColumnName("organization_membership_generation");
            e.Property(x => x.InvitationId).HasColumnName("invitation_id");
            e.Property(x => x.AssignedBy).HasColumnName("assigned_by").IsRequired();
            e.Property(x => x.JoinedAt).HasColumnName("joined_at").IsRequired();
            e.Property(x => x.ExpiresAt).HasColumnName("expires_at");
            e.Property(x => x.RevokedAt).HasColumnName("revoked_at");
            e.Property(x => x.RevokedBy).HasColumnName("revoked_by");
            e.Property(x => x.RevokeReason).HasColumnName("revoke_reason").HasMaxLength(32);
            e.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at").IsRequired();
            e.Property(x => x.RowVersion).HasColumnName("row_version").IsRequired().IsConcurrencyToken();
            e.Ignore(x => x.IsRevoked);
            e.Ignore(x => x.RoleCodes);
            e.HasIndex(x => new { x.EventId, x.UserId }).IsUnique()
                .HasFilter("revoked_at IS NULL").HasDatabaseName("event_members_event_user_active_uq");
            e.HasIndex(x => x.UserId).HasFilter("revoked_at IS NULL").HasDatabaseName("event_members_user_active_idx");
            e.HasIndex(x => x.EventId).HasFilter("revoked_at IS NULL").HasDatabaseName("event_members_event_active_idx");
            e.HasIndex(x => x.ExpiresAt).HasFilter("revoked_at IS NULL AND expires_at IS NOT NULL")
                .HasDatabaseName("event_members_expires_active_idx");
            e.HasOne(x => x.Event).WithMany().HasForeignKey(x => x.EventId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("event_members_event_id_fkey");
            e.HasMany(x => x.Roles).WithOne().HasForeignKey(x => x.EventMemberId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("event_member_roles_event_member_id_fkey");
            e.Navigation(x => x.Roles).HasField("_roles").UsePropertyAccessMode(PropertyAccessMode.Field);
        });

        modelBuilder.Entity<EventMemberRole>(e =>
        {
            e.ToTable("event_member_roles", table =>
                table.HasCheckConstraint("event_member_roles_role_chk",
                    Ticketing.Core.Contracts.EventAccess.EventRoleCodes.CheckConstraintSql("role_code")));
            e.HasKey(x => new { x.EventMemberId, x.RoleCode }).HasName("event_member_roles_pkey");
            e.Property(x => x.EventMemberId).HasColumnName("event_member_id");
            e.Property(x => x.RoleCode).HasColumnName("role_code").HasMaxLength(50);
            e.Property(x => x.AssignedBy).HasColumnName("assigned_by").IsRequired();
            e.Property(x => x.AssignedAt).HasColumnName("assigned_at").IsRequired();
            e.HasIndex(x => x.RoleCode).HasDatabaseName("event_member_roles_role_idx");
        });

        modelBuilder.Entity<EventCategory>(e =>
        {
            e.ToTable("event_categories");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Slug).IsRequired().HasMaxLength(100);
            e.Property(x => x.Name).IsRequired().HasMaxLength(200);
            e.HasIndex(x => x.Slug).IsUnique();
            e.HasIndex(x => new { x.IsActive, x.SortOrder });
        });

        modelBuilder.Entity<EventCategoryAssignment>(e =>
        {
            e.ToTable("event_category_assignments");
            e.HasKey(x => new { x.EventId, x.CategoryId });
            e.HasIndex(x => x.CategoryId);
            e.HasOne(x => x.Category)
                .WithMany()
                .HasForeignKey(x => x.CategoryId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Venue>(e =>
        {
            e.ToTable("venues");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Name).IsRequired().HasMaxLength(300);
            e.Property(x => x.Province).HasMaxLength(100);
            e.Property(x => x.District).HasMaxLength(100);
            e.Property(x => x.Ward).HasMaxLength(100);
            e.Property(x => x.AddressDetail).HasMaxLength(500);
            e.Property(x => x.TimeZone).IsRequired().HasMaxLength(64).HasDefaultValue("Asia/Ho_Chi_Minh");
            e.HasIndex(x => x.OrganizerId);
        });

        modelBuilder.Entity<Show>(e =>
        {
            e.ToTable("shows");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.EventId).IsRequired();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.MapVersionId);
            e.Property(x => x.ConfigRevision).IsRequired().HasDefaultValue(1);
            e.HasIndex(x => x.EventId);
            e.HasIndex(x => new { x.EventId, x.StartAt });
            e.HasIndex(x => x.MapVersionId);

            e.HasOne<Event>()
                .WithMany(ev => ev.Shows)
                .HasForeignKey(x => x.EventId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TicketType>(e =>
        {
            e.ToTable("ticket_types");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.ShowId).IsRequired();
            e.Property(x => x.SalesMode)
                .HasConversion<string>()
                .HasMaxLength(32)
                .HasDefaultValue(TicketSalesMode.Unconfigured);
            e.Property(x => x.PlannedCapacity);
            e.Property(x => x.SeatMapSectionId);
            e.Property(x => x.Name).IsRequired().HasMaxLength(200);
            e.Property(x => x.Price).HasPrecision(18, 2);
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.Revision).HasDefaultValue(1);
            e.HasIndex(x => x.ShowId);
            e.HasIndex(x => x.SeatMapSectionId);
            // Nullable principal columns cannot be EF alternate keys. The migration adds
            // the allocation -> ticket/section FK against this unique index explicitly.
            e.HasIndex(x => new { x.ShowId, x.Id, x.SeatMapSectionId })
                .HasDatabaseName("AK_ticket_types_ShowId_Id_SeatMapSectionId").IsUnique();
            e.HasOne<ShowMapSection>()
                .WithMany()
                .HasForeignKey(x => new { x.ShowId, x.SeatMapSectionId })
                .HasPrincipalKey(x => new { x.ShowId, x.SectionId })
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.ShowId, x.SeatMapSectionId })
                .HasFilter("\"SeatMapSectionId\" IS NOT NULL AND \"Status\" <> 'Closed'")
                .IsUnique();
            e.ToTable(t => t.HasCheckConstraint("chk_ticket_type_sales_mode",
                "(\"SalesMode\" = 'Mapped' AND \"SeatMapSectionId\" IS NOT NULL) OR " +
                "(\"SalesMode\" <> 'Mapped' AND \"SeatMapSectionId\" IS NULL)"));

            e.HasOne<Show>()
                .WithMany(s => s.TicketTypes)
                .HasForeignKey(x => x.ShowId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasAlternateKey(x => new { x.Id, x.ShowId });

            e.HasMany(x => x.SeatAllocations)
                .WithOne()
                .HasForeignKey(x => new { x.TicketTypeId, x.ShowId })
                .HasPrincipalKey(x => new { x.Id, x.ShowId })
                .OnDelete(DeleteBehavior.Cascade);
            e.Navigation(x => x.SeatAllocations)
                .HasField("_seatAllocations")
                .UsePropertyAccessMode(PropertyAccessMode.Field)
                .AutoInclude();
        });

        modelBuilder.Entity<TicketTypeSeatAllocation>(e =>
        {
            e.ToTable("ticket_type_seat_allocations");
            e.HasKey(x => new { x.ShowId, x.SeatDefinitionId });
            e.Property(x => x.ShowId).IsRequired();
            e.Property(x => x.TicketTypeId).IsRequired();
            e.Property(x => x.SeatDefinitionId).IsRequired();
            e.Property(x => x.SectionId).IsRequired();
            e.HasIndex(x => x.TicketTypeId);
            e.HasIndex(x => new { x.ShowId, x.SeatDefinitionId, x.SectionId }).IsUnique();
            e.HasOne<ShowMapSeat>()
                .WithMany()
                .HasForeignKey(x => new { x.ShowId, x.SeatDefinitionId, x.SectionId })
                .HasPrincipalKey(x => new { x.ShowId, x.SeatId, x.SectionId })
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<EventDraft>(e =>
        {
            e.ToTable("event_drafts");
            e.HasKey(x => x.EventId);
            e.Property(x => x.EventId).ValueGeneratedNever();
            e.Property(x => x.VenueId).IsRequired();
            e.Property(x => x.Revision).IsRequired().HasDefaultValue(1).IsConcurrencyToken();
            e.Property(x => x.SchemaVersion).IsRequired().HasDefaultValue(1);
            e.Property(x => x.DraftJson).IsRequired().HasColumnType("jsonb");
            e.Property(x => x.CreatedAt).IsRequired();
            e.Property(x => x.UpdatedAt).IsRequired();
            e.Property(x => x.UpdatedBy).IsRequired();

            e.HasOne<Event>()
                .WithOne()
                .HasForeignKey<EventDraft>(x => x.EventId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ShowMap>(e =>
        {
            e.ToTable("show_maps");
            e.HasKey(x => x.ShowId);
            e.Property(x => x.ShowId).ValueGeneratedNever();
            e.Property(x => x.SourceVenueMapRevision);
            e.Property(x => x.SchemaVersion).IsRequired().HasDefaultValue(1);
            e.Property(x => x.SnapshotJson).IsRequired().HasColumnType("jsonb");
            e.Property(x => x.Revision).IsRequired().HasDefaultValue(1).IsConcurrencyToken();
            e.Property(x => x.CreatedAt).IsRequired();
            e.Property(x => x.UpdatedAt).IsRequired();

            e.HasOne<Show>()
                .WithOne()
                .HasForeignKey<ShowMap>(x => x.ShowId)
                .OnDelete(DeleteBehavior.Cascade);

            e.Navigation(x => x.Images)
                .HasField("_images")
                .UsePropertyAccessMode(PropertyAccessMode.Field)
                .AutoInclude();
            e.Navigation(x => x.Sections)
                .HasField("_sections")
                .UsePropertyAccessMode(PropertyAccessMode.Field)
                .AutoInclude();
            e.Navigation(x => x.Seats)
                .HasField("_seats")
                .UsePropertyAccessMode(PropertyAccessMode.Field)
                .AutoInclude();
        });

        modelBuilder.Entity<ShowMapImage>(e =>
        {
            e.ToTable("show_map_images");
            e.HasKey(x => new { x.ShowId, x.ImageId });
            e.Property(x => x.ShowId).ValueGeneratedNever();
            e.Property(x => x.ImageId).ValueGeneratedNever();
            e.Property(x => x.ImageUrl).IsRequired().HasMaxLength(1000);
            e.Property(x => x.Rotation).IsRequired();
            e.Property(x => x.DisplayOrder).IsRequired();
            e.HasOne<ShowMap>()
                .WithMany(x => x.Images)
                .HasForeignKey(x => x.ShowId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ShowMapSection>(e =>
        {
            e.ToTable("show_map_sections");
            e.HasKey(x => new { x.ShowId, x.SectionId });
            e.Property(x => x.ShowId).ValueGeneratedNever();
            e.Property(x => x.SectionId).ValueGeneratedNever();
            e.Property(x => x.Name).IsRequired().HasMaxLength(200);
            e.Property(x => x.Type).IsRequired().HasMaxLength(16);
            e.Property(x => x.GaCapacity);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("chk_show_map_section_type",
                    "(\"Type\" = 'Ga' AND \"GaCapacity\" IS NOT NULL AND \"GaCapacity\" >= 0 AND \"GaCapacity\" <= 100000) OR " +
                    "(\"Type\" = 'Seated' AND \"GaCapacity\" IS NULL)");
            });
            e.HasOne<ShowMap>()
                .WithMany(x => x.Sections)
                .HasForeignKey(x => x.ShowId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ShowMapSeat>(e =>
        {
            e.ToTable("show_map_seats");
            e.HasKey(x => new { x.ShowId, x.SeatId });
            e.Property(x => x.ShowId).ValueGeneratedNever();
            e.Property(x => x.SeatId).ValueGeneratedNever();
            e.Property(x => x.SectionId).IsRequired();
            e.Property(x => x.RowLabel).IsRequired().HasMaxLength(50);
            e.Property(x => x.SeatNumber).IsRequired().HasMaxLength(50);
            e.Property(x => x.IsActive).IsRequired();
            e.HasIndex(x => new { x.ShowId, x.SectionId, x.RowLabel, x.SeatNumber }).IsUnique();
            e.HasIndex(x => new { x.ShowId, x.SeatId, x.SectionId }).IsUnique();
            e.HasAlternateKey(x => new { x.ShowId, x.SeatId, x.SectionId });
            e.HasOne<ShowMap>()
                .WithMany(x => x.Seats)
                .HasForeignKey(x => x.ShowId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne<ShowMapSection>()
                .WithMany()
                .HasForeignKey(x => new { x.ShowId, x.SectionId })
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
