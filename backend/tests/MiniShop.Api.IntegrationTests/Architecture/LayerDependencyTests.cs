using System.Reflection;
using NetArchTest.Rules;
using ArchResult = NetArchTest.Rules.TestResult;

namespace MiniShop.Api.IntegrationTests.Architecture;

/// <summary>
/// Giữ Dependency Rule: phụ thuộc chỉ hướng vào trong (Api → Infrastructure → Application → Domain).
/// </summary>
public sealed class LayerDependencyTests
{
    private const string _domainNs = "MiniShop.Domain";
    private const string _applicationNs = "MiniShop.Application";
    private const string _infrastructureNs = "MiniShop.Infrastructure";
    private const string _apiNs = "MiniShop.Api";

    private static readonly Assembly _domain = Domain.AssemblyReference.Assembly;
    private static readonly Assembly _application = Application.AssemblyReference.Assembly;
    private static readonly Assembly _infrastructure = Infrastructure.AssemblyReference.Assembly;

    /// <summary>Framework hạ tầng mà Domain không được biết tới.</summary>
    private static readonly string[] _infrastructureFrameworks =
    [
        "Microsoft.EntityFrameworkCore",
        "Npgsql",
        "Microsoft.AspNetCore",
        "StackExchange.Redis",
        "Microsoft.Extensions.Caching",
    ];

    [Fact]
    public void Domain_does_not_depend_on_other_layers()
    {
        var result = Types.InAssembly(_domain)
            .ShouldNot()
            .HaveDependencyOnAny(_applicationNs, _infrastructureNs, _apiNs)
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(FailingTypes(result));
    }

    [Fact]
    public void Domain_does_not_depend_on_ef_core_aspnetcore_or_redis()
    {
        var result = Types.InAssembly(_domain)
            .ShouldNot()
            .HaveDependencyOnAny(_infrastructureFrameworks)
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(FailingTypes(result));
    }

    [Fact]
    public void Domain_assembly_references_only_the_base_class_library()
    {
        var references = _domain.GetReferencedAssemblies()
            .Select(a => a.Name!)
            .Where(name => !name.StartsWith("System", StringComparison.Ordinal)
                           && name is not "netstandard" and not "mscorlib");

        references.ShouldBeEmpty();
    }

    [Fact]
    public void Application_does_not_depend_on_infrastructure_or_api()
    {
        var result = Types.InAssembly(_application)
            .ShouldNot()
            .HaveDependencyOnAny(_infrastructureNs, _apiNs)
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(FailingTypes(result));
    }

    /// <summary>
    /// Application chỉ biết abstraction; web, EF Core, driver DB và Redis thuộc Infrastructure/Api.
    /// T1.6 chốt phương án "thuần" của skill ARCH §2: ghi qua repository/IUnitOfWork, đọc qua query service
    /// ở Infrastructure — nên EF Core cũng bị cấm (không dùng <c>IApplicationDbContext</c>).
    /// </summary>
    [Fact]
    public void Application_does_not_depend_on_ef_core_aspnetcore_npgsql_or_redis()
    {
        var result = Types.InAssembly(_application)
            .ShouldNot()
            .HaveDependencyOnAny(_infrastructureFrameworks)
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(FailingTypes(result));
    }

    [Fact]
    public void Infrastructure_does_not_depend_on_api()
    {
        var result = Types.InAssembly(_infrastructure)
            .ShouldNot()
            .HaveDependencyOn(_apiNs)
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(FailingTypes(result));
    }

    [Theory]
    [InlineData(_domainNs)]
    [InlineData(_applicationNs)]
    [InlineData(_infrastructureNs)]
    public void Each_layer_assembly_contains_types_so_rules_are_not_vacuous(string assemblyName)
    {
        var assembly = Assembly.Load(assemblyName);

        Types.InAssembly(assembly).GetTypes().ShouldNotBeEmpty();
    }

    private static string FailingTypes(ArchResult result) =>
        "Vi phạm: " + string.Join(", ", result.FailingTypeNames ?? []);
}
