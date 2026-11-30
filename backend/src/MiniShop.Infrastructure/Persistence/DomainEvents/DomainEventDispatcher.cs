using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MiniShop.Application.Common;
using MiniShop.Domain.Common;

namespace MiniShop.Infrastructure.Persistence.DomainEvents;

/// <summary>
/// Gửi từng domain event tới mọi <see cref="IDomainEventHandler{TEvent}"/> đăng ký cho đúng kiểu runtime của event.
/// Chỉ <see cref="UnitOfWork"/> gọi, và chỉ sau khi commit thành công.
/// </summary>
/// <remarks>
/// Không đi qua Mediator: <c>INotification</c> là kiểu của package Mediator, Domain không được tham chiếu (architecture
/// test <c>Domain_assembly_references_only_the_base_class_library</c>), còn bọc mỗi event trong một notification ở
/// Application thì thêm một lớp kiểu cho mỗi event mà không thêm hành vi. Một vòng lặp nhỏ ở đây là đủ.
/// Lỗi của một handler được log rồi bỏ qua — dữ liệu đã commit, handler khác vẫn phải chạy.
/// </remarks>
internal sealed partial class DomainEventDispatcher(IServiceProvider services, ILogger<DomainEventDispatcher> logger)
{
    private static readonly ConcurrentDictionary<Type, EventInvoker> _invokers = new();

    public async Task DispatchAsync(IReadOnlyCollection<IDomainEvent> domainEvents, CancellationToken cancellationToken)
    {
        foreach (var domainEvent in domainEvents)
        {
            var invoker = _invokers.GetOrAdd(domainEvent.GetType(), EventInvoker.For);
            foreach (var handler in invoker.ResolveHandlers(services))
            {
                try
                {
                    await invoker.InvokeAsync(handler, domainEvent, cancellationToken);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    LogHandlerFailed(logger, ex, handler.GetType().Name, domainEvent.GetType().Name);
                }
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error,
        Message = "Domain event handler {Handler} failed for {DomainEvent}; the change was already committed")]
    private static partial void LogHandlerFailed(ILogger logger, Exception exception, string handler, string domainEvent);

    /// <summary>
    /// Cầu nối từ kiểu runtime (<c>domainEvent.GetType()</c>) sang generic <see cref="IDomainEventHandler{TEvent}"/>:
    /// dựng một lần cho mỗi kiểu event rồi cache, nên không dùng <c>MethodInfo.Invoke</c> (chậm, bọc exception).
    /// </summary>
    private abstract class EventInvoker
    {
        public static EventInvoker For(Type eventType) =>
            (EventInvoker)Activator.CreateInstance(typeof(EventInvoker<>).MakeGenericType(eventType))!;

        public abstract IEnumerable<object> ResolveHandlers(IServiceProvider services);

        public abstract ValueTask InvokeAsync(object handler, IDomainEvent domainEvent, CancellationToken cancellationToken);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance", "CA1812:Avoid uninstantiated internal classes", Justification = "Tạo qua Activator trong EventInvoker.For.")]
    private sealed class EventInvoker<TEvent> : EventInvoker
        where TEvent : IDomainEvent
    {
        public override IEnumerable<object> ResolveHandlers(IServiceProvider services) =>
            services.GetServices<IDomainEventHandler<TEvent>>();

        public override ValueTask InvokeAsync(object handler, IDomainEvent domainEvent, CancellationToken cancellationToken) =>
            ((IDomainEventHandler<TEvent>)handler).HandleAsync((TEvent)domainEvent, cancellationToken);
    }
}
