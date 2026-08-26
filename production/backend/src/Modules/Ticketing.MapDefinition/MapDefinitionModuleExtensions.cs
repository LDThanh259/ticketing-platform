using Microsoft.EntityFrameworkCore;
using Ticketing.MapDefinition.Application;
using Ticketing.MapDefinition.Application.Abstractions;
using Ticketing.MapDefinition.Infrastructure.Persistence;
using Ticketing.MapDefinition.Infrastructure.Services;

namespace Ticketing.MapDefinition;

/// <summary>
/// Composition root extension cho module MapDefinition.
/// Module dependency: (no upstream dependencies)
///
/// Layer structure (đang được triển khai dần):
///   Api/           - Controllers, request/response DTOs
///   Application/   - Use cases, commands, queries, handlers
///   Domain/        - Aggregates, entities, value objects, domain events
///   Infrastructure - Repositories, database access, external adapters
///   Contracts/     - Public interfaces và integration events cho module khác
/// </summary>
public static class MapDefinitionModuleExtensions
{
    public static IServiceCollection AddMapDefinitionModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Persistence — Postgres khi có connection string, InMemory fallback cho dev/test
        var postgresConnection = configuration.GetConnectionString("Postgres");
        var hasPostgres = !string.IsNullOrWhiteSpace(postgresConnection);

        services.AddDbContext<MapDefinitionDbContext>(options =>
        {
            if (hasPostgres)
            {
                options.UseNpgsql(postgresConnection);
            }
            else
            {
                options.UseInMemoryDatabase("mapdefinition_inmemory");
            }
        });

        // Cross-module contract: Catalog đọc section capacity qua ISeatMapReader.
        // F2 fix (bước 1): khi có Postgres dùng DbSeatMapReader — NGUỒN SỰ THẬT DUY NHẤT
        // là DB, trùng với nguồn Inventory provision (trước đây InMemory seed config tạo
        // 2 nguồn sự thật lệch nhau). InMemory chỉ còn cho dev/test thuần không DB.
        if (hasPostgres)
        {
            services.AddScoped<ISeatMapReader>(sp =>
                new DbSeatMapReader(sp.GetRequiredService<MapDefinitionDbContext>()));
        }
        else
        {
            services.AddSingleton<ISeatMapReader>(new InMemorySeatMapReader(configuration));
        }

        // Reader dùng bởi Inventory consumer (ADR-010) — Scoped vì dùng DbContext
        services.AddScoped<IMapDefinitionReader, MapDefinitionReader>();

        // Guard xóa ghế: cổng check Inventory. Khi Inventory có bảng seat-level
        // (order_seats/seat_holds — ADR-010), đăng ký implementation thật thay thế;
        // hiện tại dùng No-Op (trả rỗng có chủ đích, log cảnh báo) để không chặn
        // nhầm việc xóa ghế khi chưa có dữ liệu seat-level để đối chiếu.
        services.AddScoped<IInventoryLookupPort, NoOpInventoryLookupPort>();

        // Map Editor / customer viewer application service
        services.AddScoped<VenueMapService>();

        return services;
    }
}