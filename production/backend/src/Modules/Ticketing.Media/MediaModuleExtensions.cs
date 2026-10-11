using Minio;
using Microsoft.AspNetCore.DataProtection;
using Ticketing.Core.Contracts;
using Ticketing.Infrastructure.Outbox;
using Ticketing.Media.Application;
using Ticketing.Media.Application.Abstractions;
using Ticketing.Media.Application.Services;
using Ticketing.Media.Infrastructure.Persistence;
using Ticketing.Media.Infrastructure.Persistence.Repositories;
using Ticketing.Media.Infrastructure.Services;
using Ticketing.Media.Infrastructure.Storage.Local;
using Ticketing.Media.Infrastructure.Storage.Minio;
using Ticketing.Media.Infrastructure.Workers;
using Ticketing.Media.Options;

namespace Ticketing.Media;

/// <summary>
/// Composition root cho module Media.
/// Đăng ký storage provider (Local/MinIO theo config), DbContext, repositories,
/// application services và background workers.
/// </summary>
public static class MediaModuleExtensions
{
    public static IServiceCollection AddMediaModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Options
        services.AddMediaOptions(configuration);
        var dataProtection = services.AddDataProtection()
            .SetApplicationName("ticketing-platform");
        var keyPath = configuration["DataProtection:KeyPath"]
            ?? configuration["AuthServer:DataProtectionKeyPath"];
        if (!string.IsNullOrWhiteSpace(keyPath))
        {
            dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keyPath));
        }
        services.AddSingleton<LocalStorageUrlSigner>();

        // Persistence — Postgres khi có connection string, InMemory fallback cho dev/test
        var postgresConnection = configuration.GetConnectionString("Postgres");
        var hasPostgres = !string.IsNullOrWhiteSpace(postgresConnection);

        services.AddDbContext<MediaDbContext>(options =>
        {
            if (hasPostgres)
            {
                options.UseNpgsql(postgresConnection);
            }
            else
            {
                options.UseInMemoryDatabase("media_inmemory");
            }
        });

        services.AddScoped<IMediaRepository, MediaRepository>();
        services.AddScoped<IUploadSessionRepository, MediaRepository>();

        // Storage provider theo config: "MinIO" | "Local" (mặc định)
        var provider = configuration.GetValue("Media:StorageProvider", "Local");
        if (string.Equals(provider, "MinIO", StringComparison.OrdinalIgnoreCase))
        {
            services.Configure<MinioOptions>(configuration.GetSection("Media:MinIO"));
            services.AddSingleton<IMinioClient>(sp =>
            {
                var options = sp.GetRequiredService<IOptions<MinioOptions>>().Value;
                return new MinioClient()
                    .WithEndpoint(options.Endpoint)
                    .WithCredentials(options.AccessKey, options.SecretKey)
                    .WithSSL(options.UseSsl)
                    .Build();
            });
            services.AddSingleton<MinioStorageProvider>();
            services.AddSingleton<IStorageProvider>(sp => sp.GetRequiredService<MinioStorageProvider>());
            services.AddSingleton<IChunkedStorageProvider>(sp => sp.GetRequiredService<MinioStorageProvider>());
        }
        else
        {
            services.AddSingleton<LocalStorageProvider>();
            services.AddSingleton<IStorageProvider>(sp => sp.GetRequiredService<LocalStorageProvider>());
            services.AddSingleton<IChunkedStorageProvider>(sp => sp.GetRequiredService<LocalStorageProvider>());
        }

        // Application services
        services.AddSingleton<IUploadStrategyResolver, UploadStrategyResolver>();
        services.AddSingleton<ImageProcessingService>();
        services.AddScoped<IMediaService, MediaService>();
        services.AddScoped<MediaTranscodeService>();

        // Cross-module contracts
        services.AddScoped<IMediaReader, MediaReader>();
        services.AddScoped<IEventBannerUrlReader, MediaEventBannerUrlReader>();
        services.AddOutboxConsumer<MediaReadyConsumer>("media.ready");
        services.AddOutboxConsumer<MediaDeletedConsumer>("media.deleted");

        // Background workers
        services.AddHostedService<VideoTranscodeWorker>();
        services.AddHostedService<UploadSessionCleanupWorker>();

        return services;
    }
}
