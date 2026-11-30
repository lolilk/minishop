using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MiniShop.Application.Common;
using MiniShop.Domain.Common;
using MiniShop.Domain.Ordering;
using MiniShop.Domain.ValueObjects;
using MiniShop.Infrastructure.Persistence.DomainEvents;

namespace MiniShop.Api.IntegrationTests.Persistence;

/// <summary>N2 — cơ chế dispatch, không cần DB: chọn handler theo kiểu runtime, lỗi một handler không chặn handler khác.</summary>
public sealed class DomainEventDispatcherTests
{
    private static readonly OrderPlaced _placed = new(Guid.CreateVersion7(), Guid.CreateVersion7(), Money.Vnd(120_000));

    [Fact]
    public async Task Every_handler_registered_for_the_runtime_event_type_receives_the_event()
    {
        var first = new RecordingHandler<OrderPlaced>();
        var second = new RecordingHandler<OrderPlaced>();
        var other = new RecordingHandler<OtherEvent>();
        var dispatcher = CreateDispatcher(new ListLogger(), first, second, other);

        // Danh sách khai báo kiểu IDomainEvent: dispatcher phải tự tìm ra kiểu thật OrderPlaced.
        await dispatcher.DispatchAsync([_placed], TestContext.Current.CancellationToken);

        first.Received.ShouldBe([_placed]);
        second.Received.ShouldBe([_placed]);
        other.Received.ShouldBeEmpty();
    }

    [Fact]
    public async Task Event_without_handlers_is_a_no_op()
    {
        var logger = new ListLogger();
        var dispatcher = CreateDispatcher(logger);

        await dispatcher.DispatchAsync([new OtherEvent(), _placed], TestContext.Current.CancellationToken);

        logger.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task Failing_handler_is_logged_and_does_not_stop_the_other_handlers()
    {
        var logger = new ListLogger();
        var after = new RecordingHandler<OrderPlaced>();
        var dispatcher = CreateDispatcher(logger, new FailingHandler(), after);

        await dispatcher.DispatchAsync([_placed], TestContext.Current.CancellationToken);

        after.Received.ShouldBe([_placed]);
        var error = logger.Entries.ShouldHaveSingleItem();
        error.Level.ShouldBe(LogLevel.Error);
        error.Exception.ShouldBeOfType<InvalidOperationException>();
        error.Message.ShouldContain(nameof(FailingHandler));
        error.Message.ShouldContain(nameof(OrderPlaced));
    }

    [Fact]
    public async Task Events_are_dispatched_in_the_order_they_were_raised()
    {
        var log = new List<string>();
        var dispatcher = CreateDispatcher(
            new ListLogger(),
            new CallbackHandler<OrderPlaced>(_ => log.Add("placed")),
            new CallbackHandler<OtherEvent>(_ => log.Add("other")));

        await dispatcher.DispatchAsync([_placed, new OtherEvent(), _placed], TestContext.Current.CancellationToken);

        log.ShouldBe(["placed", "other", "placed"]);
    }

    private static DomainEventDispatcher CreateDispatcher(ILogger<DomainEventDispatcher> logger, params object[] handlers)
    {
        var services = new ServiceCollection();
        foreach (var handler in handlers)
        {
            var contract = handler.GetType().GetInterfaces()
                .Single(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IDomainEventHandler<>));
            services.AddSingleton(contract, handler);
        }

        return new DomainEventDispatcher(services.BuildServiceProvider(), logger);
    }

    public sealed record OtherEvent : IDomainEvent;

    private sealed class RecordingHandler<TEvent> : IDomainEventHandler<TEvent>
        where TEvent : IDomainEvent
    {
        public List<TEvent> Received { get; } = [];

        public ValueTask HandleAsync(TEvent domainEvent, CancellationToken cancellationToken)
        {
            Received.Add(domainEvent);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class CallbackHandler<TEvent>(Action<TEvent> callback) : IDomainEventHandler<TEvent>
        where TEvent : IDomainEvent
    {
        public ValueTask HandleAsync(TEvent domainEvent, CancellationToken cancellationToken)
        {
            callback(domainEvent);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FailingHandler : IDomainEventHandler<OrderPlaced>
    {
        public ValueTask HandleAsync(OrderPlaced domainEvent, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("boom");
    }

    private sealed class ListLogger : ILogger<DomainEventDispatcher>
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception), exception));
    }
}
