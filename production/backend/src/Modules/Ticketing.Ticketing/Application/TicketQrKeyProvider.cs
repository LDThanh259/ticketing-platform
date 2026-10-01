using Microsoft.Extensions.Options;
using Ticketing.Core.Contracts;
using Ticketing.Ticketing.Application.Qr;

namespace Ticketing.Ticketing.Application;

/// <summary>
/// D6 (đề xuất agent — còn mở): phân phối public key cho verifier qua contract
/// <see cref="ITicketQrKeyProvider"/> đặt ở Ticketing.Core. Admission đọc contract này nên
/// không cần đọc cấu hình của Ticketing; contract chỉ trả PUBLIC key.
///
/// <para>Đọc từ singleton key ring nên danh sách key luôn nhất quán với key đang ký.</para>
/// </summary>
public sealed class TicketQrKeyProvider(QrKeyRing keyRing) : ITicketQrKeyProvider
{
    public Task<IReadOnlyList<TicketQrPublicKey>> GetVerificationKeysAsync(
        CancellationToken cancellationToken = default) =>
        Task.FromResult(keyRing.VerificationKeys());
}

/// <summary>Cấu hình ký token vé: bind <c>Ticketing:Qr</c> và dựng key ring.</summary>
public static class QrSigningServiceCollectionExtensions
{
    public static IServiceCollection AddTicketingQrSigning(
        this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<QrSigningOptions>(configuration.GetSection(QrSigningOptions.SectionName));
        services.AddSingleton<QrKeyRing>();
        services.AddScoped<ITicketQrSigner, TicketQrSigner>();
        services.AddScoped<ITicketQrKeyProvider, TicketQrKeyProvider>();
        return services;
    }
}