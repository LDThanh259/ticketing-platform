using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ticketing.Inventory;
using Ticketing.Inventory.Application;
using Ticketing.Inventory.Realtime;
using Xunit;

namespace Ticketing.InventoryBooking.Tests;

/// <summary>
/// Phase 5 — kiểm tra DI lifetimes (spec §6 + đề án refactor SignalR):
/// - IAvailabilityBroadcaster phải là Singleton (nuôi SSE legacy trong migration window).
/// - IAvailabilityNotifier phải là Scoped (dùng DbContext enlist — không thể Singleton).
/// - IAvailabilityRealtimePublisher phải là Singleton (chỉ giữ IHubContext thread-safe).
/// - Trong môi trường InMemory (không Postgres) → NullAvailabilityNotifier.
/// - Trong môi trường Postgres → AvailabilityNotifier thật.
/// </summary>
public class AvailabilityDiLifetimeTests
{
    [Fact]
    public void Broadcaster_IsRegisteredAsSingleton()
    {
        var services = new ServiceCollection();
        services.AddInventoryModule(ConfigWithoutPostgres());

        var descriptor = services.First(d => d.ServiceType == typeof(IAvailabilityBroadcaster));
        Assert.Equal(ServiceLifetime.Singleton, descriptor.Lifetime);
    }

    [Fact]
    public void Notifier_IsRegisteredAsScoped()
    {
        var services = new ServiceCollection();
        services.AddInventoryModule(ConfigWithoutPostgres());

        var descriptor = services.First(d => d.ServiceType == typeof(IAvailabilityNotifier));
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
    }

    [Fact]
    public void Notifier_WithoutPostgres_UsesNullNotifier()
    {
        var services = new ServiceCollection();
        services.AddInventoryModule(ConfigWithoutPostgres());

        var descriptor = services.First(d => d.ServiceType == typeof(IAvailabilityNotifier));
        Assert.Equal(typeof(NullAvailabilityNotifier), descriptor.ImplementationType);
    }

    [Fact]
    public void Notifier_WithPostgres_UsesRealNotifier()
    {
        var services = new ServiceCollection();
        services.AddInventoryModule(ConfigWithPostgres());

        var descriptor = services.First(d => d.ServiceType == typeof(IAvailabilityNotifier));
        Assert.Equal(typeof(AvailabilityNotifier), descriptor.ImplementationType);
    }

    [Fact]
    public void Publisher_IsRegisteredAsSingleton()
    {
        var services = new ServiceCollection();
        services.AddInventoryModule(ConfigWithoutPostgres());

        var descriptor = services.First(d => d.ServiceType == typeof(IAvailabilityRealtimePublisher));
        Assert.Equal(ServiceLifetime.Singleton, descriptor.Lifetime);
    }

    [Fact]
    public void SignalRPublisher_IsRegisteredAsConcreteSingleton()
    {
        var services = new ServiceCollection();
        services.AddInventoryModule(ConfigWithoutPostgres());

        var descriptor = services.First(d => d.ServiceType == typeof(SignalRAvailabilityPublisher));
        Assert.Equal(ServiceLifetime.Singleton, descriptor.Lifetime);
    }

    [Fact]
    public void Resolve_Broadcaster_ReturnsSingletonInstanceAcrossScopes()
    {
        var services = new ServiceCollection();
        services.AddInventoryModule(ConfigWithoutPostgres());
        var provider = services.BuildServiceProvider();

        using var scope1 = provider.CreateScope();
        using var scope2 = provider.CreateScope();
        var a = scope1.ServiceProvider.GetRequiredService<IAvailabilityBroadcaster>();
        var b = scope2.ServiceProvider.GetRequiredService<IAvailabilityBroadcaster>();

        Assert.Same(a, b); // Singleton — cùng instance
    }

    [Fact]
    public void Resolve_Notifier_ReturnsNewInstancePerScope()
    {
        var services = new ServiceCollection();
        services.AddInventoryModule(ConfigWithoutPostgres());
        var provider = services.BuildServiceProvider();

        using var scope1 = provider.CreateScope();
        using var scope2 = provider.CreateScope();
        var a = scope1.ServiceProvider.GetRequiredService<IAvailabilityNotifier>();
        var b = scope2.ServiceProvider.GetRequiredService<IAvailabilityNotifier>();

        Assert.NotSame(a, b); // Scoped — instance khác nhau mỗi scope
    }

    private static IConfiguration ConfigWithoutPostgres() =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            // không có ConnectionStrings:Postgres → InMemory + NullNotifier
        }).Build();

    private static IConfiguration ConfigWithPostgres() =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Postgres"] = "Host=localhost;Database=ticketing_inv_test;Username=postgres;Password=postgres"
        }).Build();
}
