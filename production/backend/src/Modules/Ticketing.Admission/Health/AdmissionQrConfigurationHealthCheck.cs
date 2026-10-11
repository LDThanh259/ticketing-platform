using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Ticketing.Admission.Application.Qr;

namespace Ticketing.Admission.Health;

/// <summary>
/// Cổng sẵn sàng cho cấu hình verify QR phía Admission.
///
/// <para>Vì sao cần: nếu <c>Admission:Qr</c> thiếu issuer/audience, mọi lần quét vé đều trả 422
/// với mã chung — triệu chứng lúc đó là "toàn bộ vé không quét được" ở tất cả cổng, và người
/// ta sẽ đi tìm ở token, key, mạng, chứ không nghĩ rằng thiếu hai dòng cấu hình. Health check
/// gắn thẻ <c>ready</c> để pod không vào cân bằng khi cấu hình sai, thay vì cần một con người
/// đoán ra.</para>
///
/// <para>Không kiểm tra key ở đây: key do Ticketing phát và đã có health check
/// <c>ticketing:qr-signing</c> của module kia. Cổng này chỉ trả lời "phía Admission đã cấu
/// hình đúng chưa".</para>
/// </summary>
public sealed class AdmissionQrConfigurationHealthCheck(IOptions<AdmissionQrOptions> options)
    : IHealthCheck
{
    public const string Name = "ticketing:admission-qr";

    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var error = options.Value.ConfigurationError;
        return Task.FromResult(error is null
            ? HealthCheckResult.Healthy("Admission:Qr issuer/audience đã cấu hình.")
            : HealthCheckResult.Unhealthy(error));
    }
}