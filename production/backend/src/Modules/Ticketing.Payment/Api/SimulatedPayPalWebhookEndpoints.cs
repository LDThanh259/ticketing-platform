using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using System.Security.Cryptography;
using System.Text;
using Ticketing.Core.Abstractions;
using Ticketing.Payment.Application;
using Ticketing.Payment.Persistence;

namespace Ticketing.Payment.Api;

/// <summary>
/// Mô phỏng webhook PayPal cho MÔI TRƯỜNG LOCAL — chỉ để test, không dùng ở bất kỳ
/// môi trường thật nào.
///
/// <para><b>Vì sao cần.</b> Webhook PayPal thật buộc phải đăng ký endpoint trên Dashboard
/// (URL ngrok đổi mỗi lần restart nên phải sửa lại) và phải có giao dịch sandbox thật thì
/// mới có payload để ký. Đó là vòng lặp vận hành cho một ca test mà không cần kiểm chứng
/// phần đã được kiểm chứng: chữ ký ECDSA của PayPal.</para>
///
/// <para><b>Ba lớp chặn, phải đủ cả ba mới mount endpoint:</b></para>
/// <list type="number">
/// <item><b>Không phải Production.</b> Khi môi trường là Production thì extension method này
/// không được gọi — route không tồn tại, không phải chỉ trả lỗi.</item>
/// <item><b>Phải bật tay.</b> <c>Payment:SimulateWebhook:Enabled</c> mặc định <c>false</c>;
/// bật nhầm ở non-prod vẫn phải có chủ ý.</item>
/// <item><b>Chỉ loopback.</b> Endpoint tự chặn khi IP không phải loopback — nên cả khi có
/// ngrok/proxy trỏ vào, request từ internet cũng bị chặn trước khi đọc body.</item>
/// </list>
///
/// <para><b>Không tự viết trạng thái.</b> Endpoint này bỏ qua DUY NHẤT bước xác minh chữ ký
/// rồi gọi đúng <see cref="IPaymentSettlementService.ApplyVerifiedPaymentSuccessAsync"/> —
/// cùng hàm mà webhook thật dùng. Nghĩa là dedup, state transition, outbox và khoá chéo với
/// Inventory đi qua đúng đường thật; chỉ có "PayPal đã ký và gửi" là giả.</para>
///
/// <para><b>Không log token/chữ ký.</b> Log chỉ có outcome, không có payload provider.</para>
///
/// <para>Nằm dưới <c>/internal/*</c>: vùng mà <c>Program.cs</c> đã loại khỏi OpenAPI và mà
/// runbook yêu cầu ingress chặn từ ngoài. Ở đây còn chặn loopback ở tầng code để không phụ
/// thuộc hoàn toàn vào cấu hình mạng.</para>
/// </summary>
public static class SimulatedPayPalWebhookEndpoints
{
    public const string Route = "/internal/payments/paypal/simulate-webhook";
    private const string SimulatedEventIdPrefix = "sim-paypal-";

    public static IEndpointRouteBuilder MapSimulatedPayPalWebhookEndpoints(
        this IEndpointRouteBuilder app,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        // Lớp chặn 1 + 2: Production không bao giờ có route này, và mặc định là tắt.
        if (environment.IsProduction() || !IsEnabled(configuration)) return app;

        // Khoá cho lớp chặn 3. Rỗng ⇒ KHÔNG có nắp thò, chỉ còn loopback thật.
        // Không đặt mặc định trong code: giá trị mặc định đoán được là lỗ hổng — nếu
        // endpoint này lọt ra ngoài (tunnel/proxy quên chặn), kẻ gọi chỉ cần đoán đúng
        // literal là điều khiển được trạng thái thanh toán. Secret do .env sinh riêng cho
        // từng máy và git-ignored.
        var escapeKey = configuration.GetValue<string>("Payment:SimulateWebhook:Key");

        app.MapPost(Route, async Task<IResult> (
            HttpContext http,
            SimulatedPayPalWebhookRequest request,
            PaymentDbContext db,
            IPaymentSettlementService settlement,
            ILoggerFactory loggerFactory,
            CancellationToken ct) =>
        {
            // Lớp chặn 3: loopback only. Docker publish cổng thì container thấy IP nguồn là
            // địa chỉ gateway bridge chứ không phải 127.0.0.1, nên gọi từ host cũng phải qua
            // nắp thò có khoá.
            var remote = http.Connection.RemoteIpAddress;
            var isLoopback = remote is null
                || System.Net.IPAddress.IsLoopback(remote)
                || string.Equals(remote.ToString(), "::ffff:127.0.0.1", StringComparison.OrdinalIgnoreCase);
            if (!isLoopback && !HasEscapeKey(http, escapeKey))
            {
                return Results.Json(
                    new { error = "loopback_only" },
                    statusCode: StatusCodes.Status403Forbidden);
            }

            var providerReference = request.OrderId.Trim();
            if (providerReference.Length == 0)
            {
                return Results.Json(
                    new { error = "order_id_required" },
                    statusCode: StatusCodes.Status400BadRequest);
            }

            var logger = loggerFactory.CreateLogger("SimulatedPayPalWebhook");
            var attempt = await db.PaymentAttempts.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Provider == "PayPal" && x.ProviderReference == providerReference, ct);
            if (attempt is null)
            {
                logger.LogWarning(
                    "SIMULATED paypal webhook: no attempt for provider reference {ProviderReference}", providerReference);
                return Results.Ok(new { status = "ignored", reason = "unknown_provider_reference" });
            }

            // Sự kiện giả cần key ổn định trong lần chạy lại: cùng attempt + số lần thử
            // luôn cho cùng key, để test dedup vẫn kiểm được hành vi "webhook lặp" của
            // endpoint thật thay vì biến thành sự kiện mới mỗi lần bấm.
            var eventKey = $"{SimulatedEventIdPrefix}{attempt.Id:N}-{request.Attempt}";

            var result = await settlement.ApplyVerifiedPaymentSuccessAsync(new VerifiedPaymentSuccess(
                attempt.Id,
                providerReference,
                eventKey,
                request.TransactionId.Trim(),
                request.AmountMinor,
                request.Currency,
                Source: "paypal_webhook_simulated"), ct);

            logger.LogWarning(
                "SIMULATED paypal webhook settled attempt {AttemptId} event {EventKey} outcome {Outcome} ({SourceIp})",
                attempt.Id, eventKey, result.Outcome.ToString(), http.Connection.RemoteIpAddress?.ToString() ?? "unknown");

            return Results.Ok(new
            {
                status = result.Outcome switch
                {
                    PaymentSettlementOutcome.Settled => "processed",
                    PaymentSettlementOutcome.LateSuccessRefundPending => "late_success_refund_pending",
                    PaymentSettlementOutcome.Duplicate => "duplicate",
                    PaymentSettlementOutcome.AlreadyResolved => "acknowledged",
                    _ => "ignored"
                },
                outcome = result.Outcome.ToString(),
                eventKey
            });
        });

        return app;
    }

    private static bool IsEnabled(IConfiguration configuration) =>
        configuration.GetValue("Payment:SimulateWebhook:Enabled", false);

    /// <summary>
    /// Mở nắp cho môi trường đồ gộp (curl trong container, hoặc host sau Docker publish —
    /// nơi remote IP là địa chỉ bridge chứ không phải loopback). Chỉ mở khi
    /// <c>Payment:SimulateWebhook:Key</c> được cấu hình; so sánh dùng
    /// <see cref="CryptographicOperations.FixedTimeEquals"/> để không rò dần qua thời gian.
    /// </summary>
    private static bool HasEscapeKey(HttpContext http, string? expected)
    {
        if (string.IsNullOrEmpty(expected)) return false;
        if (!http.Request.Headers.TryGetValue("X-Simulated-Webhook-Key", out var provided)) return false;
        var actual = provided.ToString() ?? string.Empty;
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(actual), Encoding.UTF8.GetBytes(expected));
    }
}

/// <summary>Body của webhook mô phỏng — bám theo shape resource của PayPal thật.</summary>
public sealed record SimulatedPayPalWebhookRequest(
    /// <summary>Provider reference của attempt, tức <c>order_id</c> mà PayPal gửi trong resource.</summary>
    string OrderId,
    /// <summary>Số tiền phần nhỏ (minor unit) — ví dụ 100000 = 1.000,00 VND.</summary>
    int AmountMinor,
    /// <summary>Mã tiền, ví dụ <c>VND</c> hoặc <c>USD</c>.</summary>
    string Currency,
    /// <summary>Mã giao dịch (capture id) để truy vết giống hệt webhook thật.</summary>
    string TransactionId,
    /// <summary>Số lần thử; cùng attempt + cùng số lần thì event key giống nhau, để test dedup.</summary>
    int Attempt = 1);
