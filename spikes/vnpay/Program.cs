using VnpaySpike;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<VnpayService>();

var app = builder.Build();

app.MapPost("/api/vnpay/create-payment", (CreatePaymentReq req, VnpayService vnpay, HttpContext context) =>
{
    var ip = context.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1";
    var paymentUrl = vnpay.CreatePaymentUrl(req.OrderId, req.AmountVnd, ip);
    return Results.Ok(new { paymentUrl });
});

app.MapGet("/api/vnpay/ipn", (VnpayService vnpay, HttpContext context) =>
{
    var isValid = vnpay.ValidateSignature(context.Request.Query, out var txnRef, out var responseCode);

    if (!isValid)
    {
        return Results.Ok(new { RspCode = "97", Message = "Invalid Signature" });
    }

    // ResponseCode 00 = Success
    if (responseCode == "00")
    {
        // Check order status, update to PAID or LATE_SUCCESS_REFUND_PENDING
        return Results.Ok(new { RspCode = "00", Message = "Confirm Success" });
    }

    return Results.Ok(new { RspCode = "01", Message = "Order Failed" });
});

app.MapGet("/api/vnpay/return", (VnpayService vnpay, HttpContext context) =>
{
    var isValid = vnpay.ValidateSignature(context.Request.Query, out var txnRef, out var responseCode);
    return Results.Ok(new { isValid, txnRef, responseCode });
});

app.Run();

public record CreatePaymentReq(string OrderId, long AmountVnd);
