using FluentValidation;
using Mediator;
using MiniShop.Application.Abstractions;

namespace MiniShop.Application.Features.Orders.Commands;

/// <summary>
/// F19 — Admin huỷ đơn: New → Cancelled (đơn đã xác nhận thì không huỷ được). Gọi <c>Order.Cancel(at)</c>; xem
/// <see cref="AdminOrderTransition"/>.
/// </summary>
public sealed record CancelOrderCommand(Guid Id) : ICommand<AdminOrderDetailDto>;

public sealed class CancelOrderCommandValidator : AbstractValidator<CancelOrderCommand>
{
    public CancelOrderCommandValidator() =>
        RuleFor(x => x.Id).NotEqual(Guid.Empty).WithMessage("Đơn hàng không hợp lệ.");
}

public sealed class CancelOrderCommandHandler(
    IOrderRepository orders, IUnitOfWork unitOfWork, IAdminOrderQueries queries, TimeProvider clock)
    : ICommandHandler<CancelOrderCommand, AdminOrderDetailDto>
{
    public ValueTask<AdminOrderDetailDto> Handle(CancelOrderCommand command, CancellationToken cancellationToken) =>
        AdminOrderTransition.ApplyAsync(
            command.Id, (order, at) => order.Cancel(at), orders, unitOfWork, queries, clock, cancellationToken);
}
