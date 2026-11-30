using System.Reflection;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MiniShop.Application.Common;

namespace MiniShop.Application;

public static class DependencyInjection
{
    /// <summary>
    /// Đăng ký tầng Application: mọi <see cref="IValidator{T}"/> trong assembly (scoped, để validator dùng được
    /// repository) và mọi <see cref="IDomainEventHandler{TEvent}"/> của Application. Handler và pipeline behavior của
    /// Mediator do <c>AddMediator()</c> (source generator ở Api) đăng ký.
    /// </summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddValidatorsFromAssembly(AssemblyReference.Assembly, ServiceLifetime.Scoped, includeInternalTypes: true);
        services.AddDomainEventHandlers(AssemblyReference.Assembly);
        return services;
    }

    /// <summary>
    /// Đăng ký (scoped) mọi class trong <paramref name="assembly"/> implement <see cref="IDomainEventHandler{TEvent}"/>.
    /// Tầng ngoài có handler riêng (vd Api đẩy SignalR) gọi lại với assembly của mình. Một event có thể có nhiều
    /// handler; gọi hai lần cho cùng assembly không đăng ký trùng.
    /// </summary>
    /// <remarks>
    /// Quét bằng reflection một lần lúc khởi động (không có package quét DI nào trong bảng approved). Scoped: handler
    /// dùng chung scope (DbContext, ICurrentUser) với request đã sinh ra event.
    /// </remarks>
    public static IServiceCollection AddDomainEventHandlers(this IServiceCollection services, Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        var registrations =
            from type in assembly.GetTypes()
            where type is { IsClass: true, IsAbstract: false, IsGenericTypeDefinition: false }
            from contract in type.GetInterfaces()
            where contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(IDomainEventHandler<>)
            select ServiceDescriptor.Scoped(contract, type);

        foreach (var registration in registrations)
        {
            services.TryAddEnumerable(registration);
        }

        return services;
    }
}
