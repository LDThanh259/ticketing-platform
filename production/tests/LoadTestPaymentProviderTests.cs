using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ticketing.Payment.Contracts;
using Ticketing.Payment.Infrastructure;
using Xunit;

namespace Ticketing.Api.Tests;

public sealed class LoadTestPaymentProviderTests
{
    [Fact]
    public void PaymentModule_RegistersStubOnlyWhenExplicitlyEnabled()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Payment:LoadTestStub:Enabled"] = "true"
        }).Build();
        var services = new ServiceCollection();

        global::PaymentModuleExtensions.AddPaymentModule(services, configuration);

        using var provider = services.BuildServiceProvider();
        Assert.IsType<LoadTestPaymentProvider>(provider.GetRequiredService<IPaymentProvider>());
    }

    [Theory]
    [InlineData("USD", true)]
    [InlineData("EUR", true)]
    [InlineData("GBP", true)]
    [InlineData("VND", false)]
    [InlineData("XYZ", false)]
    public void SupportsOnlyConfiguredTwoDecimalCurrencies(string currency, bool expected) =>
        Assert.Equal(expected, new LoadTestPaymentProvider().SupportsCurrency(currency));

    [Fact]
    public async Task CheckoutIsSynthetic_AndSettlementQueriesStayPending()
    {
        var provider = new LoadTestPaymentProvider();
        var attemptId = Guid.NewGuid();
        var checkout = await provider.CreateCheckoutAsync(
            new PaymentProviderCreateRequest(attemptId, Guid.NewGuid(), "ref", 1250, "USD", "", ""),
            CancellationToken.None);

        Assert.Equal("PayPal", provider.ProviderName);
        Assert.Contains("example.invalid/load-test/LOADTEST-", checkout.RedirectUrl);
        Assert.StartsWith($"LOADTEST-{attemptId:N}", checkout.ProviderReference);
        Assert.Equal(PaymentProviderStatus.Pending,
            (await provider.CapturePaymentAsync(checkout.ProviderReference, CancellationToken.None)).Status);
        Assert.Equal(PaymentProviderStatus.Pending,
            (await provider.QueryPaymentAsync(checkout.ProviderReference, CancellationToken.None)).Status);
        Assert.Null(await provider.VerifyWebhookAsync(new PaymentProviderWebhookRequest(
            new Dictionary<string, string>(), "{}"), CancellationToken.None));
    }
}
