using FluentValidation;
using Mediator;

namespace MiniShop.Application;

// ---- Query: danh sách sản phẩm (phân trang, tìm theo tên) ----
public sealed record GetProductsQuery(string? Search, int Page, int PageSize) : IQuery<PagedResult<ProductDto>>;

public sealed class GetProductsQueryValidator : AbstractValidator<GetProductsQuery>
{
    public GetProductsQueryValidator()
    {
        RuleFor(x => x.Page).GreaterThanOrEqualTo(1).WithMessage("Trang phải từ 1.");
        RuleFor(x => x.PageSize).InclusiveBetween(1, 50).WithMessage("Mỗi trang từ 1 đến 50 sản phẩm.");
    }
}

public sealed class GetProductsQueryHandler(IProductReader reader) : IQueryHandler<GetProductsQuery, PagedResult<ProductDto>>
{
    public async ValueTask<PagedResult<ProductDto>> Handle(GetProductsQuery query, CancellationToken ct) =>
        await reader.ListAsync(query.Search, query.Page, query.PageSize, ct);
}

// ---- Query: danh sách đơn (để lấy id thử huỷ) ----
public sealed record GetOrdersQuery : IQuery<IReadOnlyList<OrderDto>>;

public sealed class GetOrdersQueryHandler(IOrderRepository orders) : IQueryHandler<GetOrdersQuery, IReadOnlyList<OrderDto>>
{
    public async ValueTask<IReadOnlyList<OrderDto>> Handle(GetOrdersQuery query, CancellationToken ct) =>
        await orders.ListAsync(ct);
}

// ---- Command: huỷ đơn (Domain tự kiểm "chỉ khi Mới") ----
public sealed record CancelOrderCommand(Guid OrderId) : ICommand;

public sealed class CancelOrderCommandValidator : AbstractValidator<CancelOrderCommand>
{
    public CancelOrderCommandValidator() => RuleFor(x => x.OrderId).NotEmpty().WithMessage("Thiếu mã đơn.");
}

public sealed class CancelOrderCommandHandler(IOrderRepository orders, IUnitOfWork uow) : ICommandHandler<CancelOrderCommand>
{
    public async ValueTask<Unit> Handle(CancelOrderCommand command, CancellationToken ct)
    {
        var order = await orders.GetAsync(command.OrderId, ct) ?? throw new NotFoundException("Không tìm thấy đơn.");
        order.Cancel();
        await uow.SaveChangesAsync(ct);
        return Unit.Value;
    }
}
