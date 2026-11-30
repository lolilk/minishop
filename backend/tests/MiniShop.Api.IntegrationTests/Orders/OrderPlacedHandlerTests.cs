using Microsoft.Extensions.Logging;
using MiniShop.Application.Features.Orders.Events;
using MiniShop.Domain.Ordering;
using MiniShop.Domain.ValueObjects;

namespace MiniShop.Api.IntegrationTests.Orders;

/// <summary>N2 — handler mẫu: log nghiệp vụ có cấu trúc, không cần DB.</summary>
public sealed class OrderPlacedHandlerTests
{
    [Fact]
    public async Task Logs_order_placed_with_structured_order_customer_and_total_only()
    {
        var logger = new StructuredLogger();
        var placed = new OrderPlaced(Guid.CreateVersion7(), Guid.CreateVersion7(), Money.Vnd(350_000));

        await new OrderPlacedHandler(logger).HandleAsync(placed, TestContext.Current.CancellationToken);

        var entry = logger.Entries.ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Information);
        entry.EventName.ShouldBe("OrderPlaced");
        entry.Properties["OrderId"].ShouldBe(placed.OrderId);
        entry.Properties["CustomerId"].ShouldBe(placed.CustomerId);
        entry.Properties["Total"].ShouldBe(350_000m);
        entry.Properties["Currency"].ShouldBe("VND");
        // Đúng các field trên (+ template): không lọt thêm field nào, nhất là thông tin giao hàng.
        entry.Properties.Keys.ShouldBe(["OrderId", "CustomerId", "Total", "Currency", "{OriginalFormat}"], ignoreOrder: true);
    }

    private sealed class StructuredLogger : ILogger<OrderPlacedHandler>
    {
        public List<(LogLevel Level, string? EventName, Dictionary<string, object?> Properties)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var properties = state is IEnumerable<KeyValuePair<string, object?>> pairs
                ? pairs.ToDictionary(p => p.Key, p => p.Value)
                : [];
            Entries.Add((logLevel, eventId.Name, properties));
        }
    }
}
