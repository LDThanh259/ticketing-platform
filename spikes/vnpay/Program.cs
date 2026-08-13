using VnpaySpike;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<VnpayService>();
builder.Services.AddSingleton<PaymentStateStore>();

var app = builder.Build();

app.MapPost("/api/vnpay/create-payment", (CreatePaymentReq req, VnpayService vnpay, PaymentStateStore orders, HttpContext context) =>
{
    var ip = context.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1";
    orders.Create(req.OrderId, req.AmountVnd, TimeSpan.FromMinutes(15));
    var paymentUrl = vnpay.CreatePaymentUrl(req.OrderId, req.AmountVnd, ip);
    return Results.Ok(new { paymentUrl });
});

app.MapGet("/api/vnpay/ipn", (VnpayService vnpay, PaymentStateStore orders, HttpContext context) =>
{
    var result = vnpay.ProcessIpn(context.Request.Query, orders);
    return Results.Ok(new { result.RspCode, result.Message, decision = result.Decision.ToString() });
});

app.MapGet("/api/vnpay/return", (VnpayService vnpay, HttpContext context) =>
{
    var isValid = vnpay.ValidateSignature(context.Request.Query, out var txnRef, out var responseCode);
    return Results.Ok(new { isValid, txnRef, responseCode });
});

app.Run();

public record CreatePaymentReq(string OrderId, long AmountVnd);

public partial class Program { }
