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
    public DbSet<Venue> Venues => Set<Venue>();
    public DbSet<Show> Shows => Set<Show>();
    public DbSet<TicketType> TicketTypes => Set<TicketType>();
    public DbSet<EventCategory> EventCategories => Set<EventCategory>();
    public DbSet<EventCategoryAssignment> EventCategoryAssignments => Set<EventCategoryAssignment>();
    public DbSet<EventDraft> EventDrafts => Set<EventDraft>();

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
            e.HasIndex(x => new { x.ShowId, x.SeatMapSectionId })
                .HasFilter("\"SeatMapSectionId\" IS NOT NULL AND \"Status\" <> 'Closed'")
                .IsUnique();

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
            e.HasIndex(x => x.TicketTypeId);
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
    }
}
