using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;
using MiniShop.Domain.Ordering;

namespace MiniShop.Application.Features.Orders.Commands;

/// <summary>
/// Khung chung của 3 hành động admin (F19): nạp aggregate → gọi ĐÚNG một method Domain (kèm thời điểm từ
/// <see cref="TimeProvider"/>) → lưu → đọc lại chi tiết. Method Domain raise <see cref="OrderStatusChanged"/>; event được
/// dispatch sau commit trong <see cref="IUnitOfWork.SaveChangesAsync"/> (N8: đẩy SignalR tới chủ đơn).
/// <list type="bullet">
/// <item>Không có đơn → <see cref="NotFoundException"/> (404).</item>
/// <item>Sai luồng → <see cref="InvalidOrderStateTransitionException"/> do Domain ném (409, code <c>order.invalid_transition</c>).</item>
/// <item>Hai admin (hoặc admin và khách) cùng sửa: bên lưu sau trượt <c>xmin</c> → <c>DbUpdateConcurrencyException</c>
/// (409, code <c>concurrency_conflict</c>).</item>
/// </list>
/// Không nhận <c>version</c> từ client: hành động được kiểm tra trên trạng thái MỚI NHẤT trong DB, nên UI cũ bấm nút
/// đã hết hợp lệ vẫn nhận 409 sai luồng; <c>xmin</c> chặn khe đua giữa lúc nạp và lúc lưu.
/// </summary>
internal static class AdminOrderTransition
{
    public static async ValueTask<AdminOrderDetailDto> ApplyAsync(
        Guid orderId,
        Action<Order, DateTimeOffset> transition,
        IOrderRepository orders,
        IUnitOfWork unitOfWork,
        IAdminOrderQueries queries,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var order = await orders.GetByIdAsync(orderId, cancellationToken)
            ?? throw new NotFoundException("Order", orderId);

        transition(order, clock.GetUtcNow());
        await unitOfWork.SaveChangesAsync(cancellationToken);

        // Đọc lại qua read side để trả đúng shape của GET chi tiết (kèm thông tin khách và cờ canX mới).
        return await queries.GetOrderAsync(orderId, cancellationToken)
            ?? throw new NotFoundException("Order", orderId);
    }
}
