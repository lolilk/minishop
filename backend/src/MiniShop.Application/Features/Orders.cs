using FluentValidation;
using Mediator;
using MiniShop.Domain;

namespace MiniShop.Application;

public sealed record PlaceOrderCommand(string RecipientName, string Phone, string Address) : ICommand<CreatedDto>;

public sealed class PlaceOrderCommandValidator : AbstractValidator<PlaceOrderCommand>
{
    public PlaceOrderCommandValidator()
    {
        RuleFor(x => x.RecipientName).NotEmpty().WithMessage("Nhập tên người nhận.")
            .MaximumLength(100).WithMessage("Tên tối đa 100 ký tự.");
        RuleFor(x => x.Phone).Matches(@"^0\d{9}$").WithMessage("Số điện thoại gồm 10 số, bắt đầu bằng 0.");
        RuleFor(x => x.Address).NotEmpty().WithMessage("Nhập địa chỉ.")
            .MaximumLength(300).WithMessage("Địa chỉ tối đa 300 ký tự.");
    }
}

/// <summary>Luồng đặt hàng của đề: lấy giỏ từ Redis qua interface → Order.Create() → lưu đơn + chi tiết trong 1 transaction.</summary>
public sealed class PlaceOrderCommandHandler(
    ICurrentUser user, ICartStore cart, IProductRepository products, IOrderRepository orders, IUnitOfWork uow)
    : ICommandHandler<PlaceOrderCommand, CreatedDto>
{
    public async ValueTask<CreatedDto> Handle(PlaceOrderCommand c, CancellationToken ct)
    {
        var userId = user.RequireUserId();
        var items = await cart.GetAsync(userId, ct);
        var found = await products.GetManyAsync(items.Keys, ct);
        if (found.Count != items.Count) throw new DomainException("Giỏ có sản phẩm không còn tồn tại, hãy kiểm tra lại giỏ.");

        var shipping = new ShippingInfo(c.RecipientName.Trim(), c.Phone.Trim(), c.Address.Trim());
        var order = Order.Create(userId, shipping, found.Select(p => (p, items[p.Id])));
        orders.Add(order);
        await uow.SaveChangesAsync(ct); // EF lưu đơn + các dòng trong cùng một transaction
        await cart.ClearAsync(userId, ct);
        return new CreatedDto(order.Id);
    }
}

public sealed record GetMyOrdersQuery(int Page, int PageSize) : IQuery<PagedResult<OrderSummaryDto>>;

public sealed class GetMyOrdersQueryHandler(ICurrentUser user, IOrderReader reader) : IQueryHandler<GetMyOrdersQuery, PagedResult<OrderSummaryDto>>
{
    public async ValueTask<PagedResult<OrderSummaryDto>> Handle(GetMyOrdersQuery q, CancellationToken ct) =>
        await reader.ListAsync(user.RequireUserId(), null, Math.Max(q.Page, 1), Math.Clamp(q.PageSize, 1, 50), ct);
}

public sealed record GetMyOrderQuery(Guid Id) : IQuery<OrderDetailDto>;

public sealed class GetMyOrderQueryHandler(ICurrentUser user, IOrderReader reader) : IQueryHandler<GetMyOrderQuery, OrderDetailDto>
{
    // Quy tắc 2: đơn của người khác trả 404 như đơn không tồn tại (không lộ là có đơn đó).
    public async ValueTask<OrderDetailDto> Handle(GetMyOrderQuery q, CancellationToken ct) =>
        await reader.GetAsync(q.Id, user.RequireUserId(), ct) ?? throw new NotFoundException("Không tìm thấy đơn.");
}

public sealed record CancelMyOrderCommand(Guid Id) : ICommand;

public sealed class CancelMyOrderCommandValidator : AbstractValidator<CancelMyOrderCommand>
{
    public CancelMyOrderCommandValidator() => RuleFor(x => x.Id).NotEmpty().WithMessage("Thiếu mã đơn.");
}

public sealed class CancelMyOrderCommandHandler(ICurrentUser user, IOrderRepository orders, IUnitOfWork uow)
    : ICommandHandler<CancelMyOrderCommand>
{
    public async ValueTask<Unit> Handle(CancelMyOrderCommand c, CancellationToken ct)
    {
        var order = await orders.GetForCustomerAsync(c.Id, user.RequireUserId(), ct)
            ?? throw new NotFoundException("Không tìm thấy đơn.");
        order.Cancel(); // Quy tắc 2: chỉ khi còn "Mới", sai → 409
        await uow.SaveChangesAsync(ct);
        return Unit.Value;
    }
}
