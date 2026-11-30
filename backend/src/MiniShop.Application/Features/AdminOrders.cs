using FluentValidation;
using Mediator;
using MiniShop.Domain;

namespace MiniShop.Application;

/// <summary>Status: New | Confirmed | Completed | Cancelled; bỏ trống = tất cả.</summary>
public sealed record GetOrdersQuery(string? Status, int Page, int PageSize) : IQuery<PagedResult<OrderSummaryDto>>;

public sealed class GetOrdersQueryValidator : AbstractValidator<GetOrdersQuery>
{
    public GetOrdersQueryValidator() =>
        RuleFor(x => x.Status).IsEnumName(typeof(OrderStatus)).WithMessage("Trạng thái: New, Confirmed, Completed, Cancelled.");
}

public sealed class GetOrdersQueryHandler(IOrderReader reader) : IQueryHandler<GetOrdersQuery, PagedResult<OrderSummaryDto>>
{
    public async ValueTask<PagedResult<OrderSummaryDto>> Handle(GetOrdersQuery q, CancellationToken ct)
    {
        OrderStatus? status = Enum.TryParse<OrderStatus>(q.Status, out var s) ? s : null;
        return await reader.ListAsync(null, status, Math.Max(q.Page, 1), Math.Clamp(q.PageSize, 1, 50), ct);
    }
}

public sealed record GetOrderQuery(Guid Id) : IQuery<OrderDetailDto>;

public sealed class GetOrderQueryHandler(IOrderReader reader) : IQueryHandler<GetOrderQuery, OrderDetailDto>
{
    public async ValueTask<OrderDetailDto> Handle(GetOrderQuery q, CancellationToken ct) =>
        await reader.GetAsync(q.Id, null, ct) ?? throw new NotFoundException("Không tìm thấy đơn.");
}

/// <summary>Action: confirm | complete | cancel. Sai luồng → Domain ném lỗi → 409.</summary>
public sealed record ChangeOrderStatusCommand(Guid Id, string Action) : ICommand;

public sealed class ChangeOrderStatusCommandValidator : AbstractValidator<ChangeOrderStatusCommand>
{
    public ChangeOrderStatusCommandValidator() =>
        RuleFor(x => x.Action).Must(a => a is "confirm" or "complete" or "cancel").WithMessage("Action: confirm, complete hoặc cancel.");
}

public sealed class ChangeOrderStatusCommandHandler(IOrderRepository orders, IUnitOfWork uow) : ICommandHandler<ChangeOrderStatusCommand>
{
    public async ValueTask<Unit> Handle(ChangeOrderStatusCommand c, CancellationToken ct)
    {
        var order = await orders.GetAsync(c.Id, ct) ?? throw new NotFoundException("Không tìm thấy đơn.");
        switch (c.Action)
        {
            case "confirm": order.Confirm(); break;
            case "complete": order.Complete(); break;
            default: order.Cancel(); break;
        }
        await uow.SaveChangesAsync(ct);
        return Unit.Value;
    }
}
