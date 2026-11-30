using Microsoft.AspNetCore.SignalR;
using MiniShop.Application.Common;
using MiniShop.Domain.Ordering;

namespace MiniShop.Api.Realtime;

/// <summary>
/// N8 — Đẩy <c>OrderStatusChanged</c> tới mọi kết nối (mọi tab) của CHỦ ĐƠN khi đơn đổi trạng thái. Chạy SAU commit
/// (dispatcher của N2 gọi từ <c>IUnitOfWork.SaveChangesAsync</c>), nên client nhận thông báo thì refetch là thấy dữ liệu
/// mới. Không có ai kết nối → không gửi gì, không lỗi; lỗi gửi chỉ được dispatcher log, request của admin vẫn 200.
/// </summary>
/// <remarks>
/// Đăng ký bằng <c>AddDomainEventHandlers(AssemblyReference.Assembly)</c> trong <c>AddApi()</c>. Chỉ gửi định danh +
/// trạng thái + thời điểm, không gửi thông tin giao hàng.
/// </remarks>
public sealed class OrderStatusChangedNotifier(IHubContext<OrderHub, IOrderClient> hub) : IDomainEventHandler<OrderStatusChanged>
{
    public async ValueTask HandleAsync(OrderStatusChanged domainEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        // User id = claim "sub" (SubjectUserIdProvider) = Guid.ToString() mà JwtTokenService ghi vào token.
        await hub.Clients.User(domainEvent.CustomerId.ToString())
            .OrderStatusChanged(new OrderStatusChangedMessage(domainEvent.OrderId, domainEvent.Status, domainEvent.OccurredAt));
    }
}
