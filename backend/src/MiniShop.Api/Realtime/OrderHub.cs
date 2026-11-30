using Microsoft.AspNetCore.SignalR;
using MiniShop.Domain.Ordering;

namespace MiniShop.Api.Realtime;

/// <summary>
/// N8 — Hub realtime trạng thái đơn tại <see cref="Path"/>. Chỉ đẩy xuống (server → client): hub không có method nào
/// cho client gọi lên, mọi thông báo đi từ <see cref="OrderStatusChangedNotifier"/> qua <c>IHubContext</c>.
/// Kết nối phải đăng nhập (<c>RequireAuthorization()</c> ở <see cref="RealtimeExtensions.MapRealtimeHubs"/>); người
/// nhận xác định bằng <c>Clients.User(sub)</c> (<see cref="SubjectUserIdProvider"/>), nên không cần group.
/// </summary>
public sealed class OrderHub : Hub<IOrderClient>
{
    public const string Path = RealtimeExtensions.HubsPrefix + "/orders";
}

/// <summary>
/// Method mà client (trình duyệt) lắng nghe — hub strongly typed: tên method C# chính là tên event phía JS
/// (<c>connection.on("OrderStatusChanged", ...)</c>), đổi tên ở đây là vỡ hợp đồng với frontend.
/// </summary>
public interface IOrderClient
{
    Task OrderStatusChanged(OrderStatusChangedMessage message);
}

/// <summary>
/// Payload của <c>OrderStatusChanged</c> (hợp đồng N8): JSON camelCase
/// <c>{ "orderId": "…", "status": "Confirmed" | "Completed" | "Cancelled", "occurredAt": "…" }</c>.
/// <c>status</c> là tên enum dạng chuỗi (JSON protocol của SignalR có <c>JsonStringEnumConverter</c>, giống HTTP API).
/// </summary>
/// <param name="OrderId">Đơn vừa đổi trạng thái.</param>
/// <param name="Status">Trạng thái mới.</param>
/// <param name="OccurredAt">Thời điểm chuyển (UTC, ISO 8601).</param>
public sealed record OrderStatusChangedMessage(Guid OrderId, OrderStatus Status, DateTimeOffset OccurredAt);
