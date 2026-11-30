using Microsoft.Extensions.Logging;
using MiniShop.Application.Common;
using MiniShop.Domain.Ordering;
using MiniShop.Domain.ValueObjects;

namespace MiniShop.Application.Features.Orders.Events;

/// <summary>
/// N2 — Ghi log nghiệp vụ có cấu trúc khi một đơn đã được lưu: <c>OrderId</c>, <c>CustomerId</c>, <c>Total</c>,
/// <c>Currency</c> là property riêng để lọc/đếm trên Seq/ELK. Cố ý không log tên, số điện thoại, địa chỉ người nhận.
/// </summary>
public sealed partial class OrderPlacedHandler(ILogger<OrderPlacedHandler> logger) : IDomainEventHandler<OrderPlaced>
{
    public ValueTask HandleAsync(OrderPlaced domainEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        LogOrderPlaced(logger, domainEvent.OrderId, domainEvent.CustomerId, domainEvent.Total.Amount, Money.Currency);
        return ValueTask.CompletedTask;
    }

    [LoggerMessage(EventId = 2001, EventName = "OrderPlaced", Level = LogLevel.Information,
        Message = "Order {OrderId} placed by customer {CustomerId}, total {Total} {Currency}")]
    private static partial void LogOrderPlaced(ILogger logger, Guid orderId, Guid customerId, decimal total, string currency);
}
