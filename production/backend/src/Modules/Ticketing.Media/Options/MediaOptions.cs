namespace Ticketing.Media.Options;

/// <summary>
/// Đăng ký các option trong bộ configuration bởi DI.
/// </summary>
public static class MediaOptions
{
    public const string SectionName = "Media";

    public static IServiceCollection AddMediaOptions(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<MediaModuleOptions>(
            configuration.GetSection(SectionName));
        return services;
    }
}
