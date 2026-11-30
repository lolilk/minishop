using MiniShop.Domain.Common;
using MiniShop.Domain.ValueObjects;

namespace MiniShop.Domain.Ordering;

/// <summary>
/// Raise trong <see cref="Order.Create"/>. Được dispatch tới handler ở Application chỉ SAU khi đơn đã commit (N2);
/// chỉ mang định danh + tổng tiền, không mang thông tin giao hàng (dữ liệu cá nhân).
/// </summary>
public sealed record OrderPlaced(Guid OrderId, Guid CustomerId, Money Total) : IDomainEvent;
