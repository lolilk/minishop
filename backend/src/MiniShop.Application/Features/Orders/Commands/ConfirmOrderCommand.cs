using FluentValidation;
using Mediator;
using MiniShop.Application.Abstractions;

namespace MiniShop.Application.Features.Orders.Commands;

/// <summary>F19 — Admin xác nhận đơn: New → Confirmed. Gọi <c>Order.Confirm(at)</c>; xem <see cref="AdminOrderTransition"/>.</summary>
public sealed record ConfirmOrderCommand(Guid Id) : ICommand<AdminOrderDetailDto>;

public sealed class ConfirmOrderCommandValidator : AbstractValidator<ConfirmOrderCommand>
{
    public ConfirmOrderCommandValidator() =>
        RuleFor(x => x.Id).NotEqual(Guid.Empty).WithMessage("Đơn hàng không hợp lệ.");
}

public sealed class ConfirmOrderCommandHandler(
    IOrderRepository orders, IUnitOfWork unitOfWork, IAdminOrderQueries queries, TimeProvider clock)
    : ICommandHandler<ConfirmOrderCommand, AdminOrderDetailDto>
{
    public ValueTask<AdminOrderDetailDto> Handle(ConfirmOrderCommand command, CancellationToken cancellationToken) =>
        AdminOrderTransition.ApplyAsync(
            command.Id, (order, at) => order.Confirm(at), orders, unitOfWork, queries, clock, cancellationToken);
}
