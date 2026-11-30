using FluentValidation;
using Mediator;
using MiniShop.Application.Abstractions;

namespace MiniShop.Application.Features.Orders.Commands;

/// <summary>F19 — Admin hoàn thành đơn: Confirmed → Completed. Gọi <c>Order.Complete(at)</c>; xem <see cref="AdminOrderTransition"/>.</summary>
public sealed record CompleteOrderCommand(Guid Id) : ICommand<AdminOrderDetailDto>;

public sealed class CompleteOrderCommandValidator : AbstractValidator<CompleteOrderCommand>
{
    public CompleteOrderCommandValidator() =>
        RuleFor(x => x.Id).NotEqual(Guid.Empty).WithMessage("Đơn hàng không hợp lệ.");
}

public sealed class CompleteOrderCommandHandler(
    IOrderRepository orders, IUnitOfWork unitOfWork, IAdminOrderQueries queries, TimeProvider clock)
    : ICommandHandler<CompleteOrderCommand, AdminOrderDetailDto>
{
    public ValueTask<AdminOrderDetailDto> Handle(CompleteOrderCommand command, CancellationToken cancellationToken) =>
        AdminOrderTransition.ApplyAsync(
            command.Id, (order, at) => order.Complete(at), orders, unitOfWork, queries, clock, cancellationToken);
}
