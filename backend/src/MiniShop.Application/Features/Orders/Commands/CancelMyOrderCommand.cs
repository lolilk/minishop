using FluentValidation;
using Mediator;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;
using MiniShop.Domain.Ordering;

namespace MiniShop.Application.Features.Orders.Commands;

/// <summary>
/// F13 — Khách tự huỷ đơn của mình (Quy tắc 2). Không có đơn hoặc không phải chủ đơn → 404 (cùng một response);
/// đơn không còn <c>New</c> → 409 (<see cref="InvalidOrderStateTransitionException"/>). Hai request chạy đua (khách huỷ
/// đúng lúc admin xác nhận) được chặn bằng concurrency token <c>xmin</c>: bên lưu sau nhận 409.
/// </summary>
public sealed record CancelMyOrderCommand(Guid Id) : ICommand<MyOrderDetailDto>;

public sealed class CancelMyOrderCommandValidator : AbstractValidator<CancelMyOrderCommand>
{
    public CancelMyOrderCommandValidator() =>
        RuleFor(x => x.Id).NotEqual(Guid.Empty).WithMessage("Đơn hàng không hợp lệ.");
}

public sealed class CancelMyOrderCommandHandler(
    ICurrentUser currentUser, IOrderRepository orders, IUnitOfWork unitOfWork, TimeProvider clock)
    : ICommandHandler<CancelMyOrderCommand, MyOrderDetailDto>
{
    public async ValueTask<MyOrderDetailDto> Handle(CancelMyOrderCommand command, CancellationToken cancellationToken)
    {
        var customerId = currentUser.RequireUserId();
        var order = await orders.GetByIdAsync(command.Id, cancellationToken);
        if (order is null || order.CustomerId != customerId)
        {
            // Cùng exception cho "không có" và "của người khác" → response 404 giống hệt nhau.
            throw new NotFoundException("Order", command.Id);
        }

        order.CancelByCustomer(customerId, clock.GetUtcNow()); // sai trạng thái → InvalidOrderStateTransitionException → 409
        // Commit rồi mới dispatch OrderStatusChanged (N8: tab khác của chính khách cũng cập nhật).
        await unitOfWork.SaveChangesAsync(cancellationToken); // xmin đổi giữa chừng → DbUpdateConcurrencyException → 409
        return order.ToMyOrderDetail();
    }
}
