using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using MiniShop.Api.Security;
using MiniShop.Application;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;
using MiniShop.Application.Features.Orders.Events;
using MiniShop.Domain.Ordering;
using MiniShop.Infrastructure;
using MiniShop.Infrastructure.Caching;

namespace MiniShop.Api.IntegrationTests.Architecture;

/// <summary>AddApplication() + AddInfrastructure() + ICurrentUser của Api đủ để resolve mọi port đã implement.</summary>
public sealed class DependencyInjectionTests
{
    [Theory]
    [InlineData(typeof(IOrderRepository))]
    [InlineData(typeof(IProductRepository))]
    [InlineData(typeof(IUnitOfWork))]
    [InlineData(typeof(IFileStorage))]
    [InlineData(typeof(ICurrentUser))]
    [InlineData(typeof(IIdentityService))]
    [InlineData(typeof(ITokenService))]
    [InlineData(typeof(IRefreshTokenService))]
    [InlineData(typeof(ICatalogQueries))]
    [InlineData(typeof(ICatalogCacheInvalidator))]
    [InlineData(typeof(ICartStore))]
    [InlineData(typeof(ICartQueries))]
    public void Port_resolves_from_composed_container(Type port)
    {
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService(port).ShouldNotBeNull();
    }

    [Fact]
    public void Public_catalog_reads_go_through_the_cache_decorator()
    {
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<ICatalogQueries>().ShouldBeOfType<CachedCatalogQueries>();
    }

    [Fact]
    public void Domain_event_handlers_from_application_are_registered_scoped()
    {
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetServices<IDomainEventHandler<OrderPlaced>>()
            .ShouldHaveSingleItem().ShouldBeOfType<OrderPlacedHandler>();
    }

    [Fact]
    public void Outer_layer_handlers_add_to_application_handlers_without_duplicates()
    {
        // Như Api sẽ làm cho handler đẩy SignalR (N8): quét thêm assembly của mình, có thể gọi lặp.
        var services = new ServiceCollection()
            .AddApplication()
            .AddDomainEventHandlers(typeof(DependencyInjectionTests).Assembly)
            .AddDomainEventHandlers(typeof(DependencyInjectionTests).Assembly);

        var handlers = services
            .Where(d => d.ServiceType == typeof(IDomainEventHandler<OrderPlaced>))
            .ToList();

        handlers.ShouldAllBe(d => d.Lifetime == ServiceLifetime.Scoped);
        handlers.Select(d => d.ImplementationType).ShouldContain(typeof(OrderPlacedHandler));
        handlers.Count.ShouldBeGreaterThan(1);
        handlers.Select(d => d.ImplementationType).Distinct().Count().ShouldBe(handlers.Count);
    }

    [Fact]
    public void Without_redis_connection_string_hybrid_cache_runs_memory_only()
    {
        using var provider = BuildProvider();

        provider.GetService<IDistributedCache>().ShouldBeNull();
        provider.GetRequiredService<HybridCache>().ShouldNotBeNull();
    }

    [Fact]
    public void With_redis_connection_string_redis_is_the_l2_cache()
    {
        // Không mở kết nối lúc resolve: chỉ kiểm đăng ký.
        using var provider = BuildProvider(redis: "localhost:6379");

        provider.GetRequiredService<IDistributedCache>().ShouldBeAssignableTo<RedisCache>();
    }

    private static ServiceProvider BuildProvider(string? redis = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                // Chỉ dựng DbContext, không mở kết nối.
                ["ConnectionStrings:Postgres"] = "Host=localhost;Database=unused",
                ["ConnectionStrings:Redis"] = redis,
            })
            .Build();

        // Host thật luôn có IConfiguration (JwtBearer, BindConfiguration đọc từ đó) và IHostEnvironment (DataSeeder).
        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(configuration)
            .AddSingleton<IHostEnvironment>(new HostingEnvironment { EnvironmentName = Environments.Production })
            .AddLogging()
            .AddApplication()
            .AddInfrastructure(configuration)
            .AddHttpContextAccessor()
            .AddScoped<ICurrentUser, HttpContextCurrentUser>();
        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true,
        });
    }
}
