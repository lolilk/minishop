using MiniShop.Application.Abstractions;
using NetArchTest.Rules;

namespace MiniShop.Api.IntegrationTests.Architecture;

/// <summary>
/// Port ở Application, adapter ở Infrastructure/Api (T1.6): Application khai báo interface,
/// không tự implement; implementation không lộ ra ngoài Infrastructure.
/// </summary>
public sealed class AbstractionTests
{
    private static readonly Type[] _ports =
    [
        typeof(IOrderRepository), typeof(IProductRepository), typeof(IUnitOfWork),
        typeof(ICartStore), typeof(ICurrentUser), typeof(IFileStorage),
        typeof(IIdentityService), typeof(ITokenService), typeof(IRefreshTokenService),
        typeof(ICatalogQueries), typeof(ICatalogCacheInvalidator),
        typeof(ICategoryRepository), typeof(IAdminCatalogQueries), typeof(ICartQueries),
        typeof(IOrderQueries), typeof(IAdminOrderQueries),
    ];

    [Fact]
    public void Ports_are_interfaces_in_application_abstractions()
    {
        foreach (var port in _ports)
        {
            port.IsInterface.ShouldBeTrue(port.Name);
            port.Assembly.ShouldBe(Application.AssemblyReference.Assembly, port.Name);
            port.Namespace.ShouldBe("MiniShop.Application.Abstractions", port.Name);
        }
    }

    [Fact]
    public void Application_does_not_implement_its_own_ports()
    {
        var implementations = Application.AssemblyReference.Assembly.GetTypes()
            .Where(t => t is { IsClass: true } && _ports.Any(p => p.IsAssignableFrom(t)))
            .Select(t => t.FullName);

        implementations.ShouldBeEmpty();
    }

    [Fact]
    public void Infrastructure_port_implementations_are_internal()
    {
        var result = Types.InAssembly(Infrastructure.AssemblyReference.Assembly)
            .That().ImplementInterface(typeof(IOrderRepository))
            .Or().ImplementInterface(typeof(IProductRepository))
            .Or().ImplementInterface(typeof(IUnitOfWork))
            .Or().ImplementInterface(typeof(IFileStorage))
            .Or().ImplementInterface(typeof(IIdentityService))
            .Or().ImplementInterface(typeof(ITokenService))
            .Or().ImplementInterface(typeof(IRefreshTokenService))
            .Or().ImplementInterface(typeof(ICatalogQueries))
            .Or().ImplementInterface(typeof(ICatalogCacheInvalidator))
            .Or().ImplementInterface(typeof(ICategoryRepository))
            .Or().ImplementInterface(typeof(IAdminCatalogQueries))
            .Or().ImplementInterface(typeof(ICartStore))
            .Or().ImplementInterface(typeof(ICartQueries))
            .Or().ImplementInterface(typeof(IOrderQueries))
            .Or().ImplementInterface(typeof(IAdminOrderQueries))
            .Should().NotBePublic()
            .GetResult();

        result.IsSuccessful.ShouldBeTrue("Public: " + string.Join(", ", result.FailingTypeNames ?? []));
    }
}
