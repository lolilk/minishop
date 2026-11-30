using FluentValidation;
using Mediator;
using MiniShop.Domain;

namespace MiniShop.Application;

internal static class CartBuilder
{
    /// <summary>Ghép giỏ (id → số lượng) với sản phẩm hiện tại; sản phẩm đã xoá thì bỏ khỏi giỏ.</summary>
    public static async Task<CartDto> BuildAsync(Dictionary<Guid, int> items, IProductRepository products, CancellationToken ct)
    {
        var found = await products.GetManyAsync(items.Keys, ct);
        var lines = found
            .Select(p => new CartLineDto(p.Id, p.Name, p.Price.Amount, items[p.Id], p.Price.Times(items[p.Id]).Amount, p.ImageUrl, !p.IsHidden))
            .OrderBy(l => l.Name)
            .ToList();
        return new CartDto(lines, lines.Where(l => l.Available).Sum(l => l.LineTotal));
    }
}

public sealed record GetCartQuery : IQuery<CartDto>;

public sealed class GetCartQueryHandler(ICurrentUser user, ICartStore cart, IProductRepository products) : IQueryHandler<GetCartQuery, CartDto>
{
    public async ValueTask<CartDto> Handle(GetCartQuery q, CancellationToken ct) =>
        await CartBuilder.BuildAsync(await cart.GetAsync(user.RequireUserId(), ct), products, ct);
}

public sealed record AddToCartCommand(Guid ProductId, int Quantity) : ICommand<CartDto>;

public sealed class AddToCartCommandValidator : AbstractValidator<AddToCartCommand>
{
    public AddToCartCommandValidator()
    {
        RuleFor(x => x.ProductId).NotEmpty().WithMessage("Thiếu sản phẩm.");
        RuleFor(x => x.Quantity).InclusiveBetween(1, 99).WithMessage("Số lượng từ 1 đến 99.");
    }
}

public sealed class AddToCartCommandHandler(ICurrentUser user, ICartStore cart, IProductRepository products)
    : ICommandHandler<AddToCartCommand, CartDto>
{
    public async ValueTask<CartDto> Handle(AddToCartCommand c, CancellationToken ct)
    {
        var userId = user.RequireUserId();
        var product = await products.GetAsync(c.ProductId, ct) ?? throw new NotFoundException("Không tìm thấy sản phẩm.");
        if (product.IsHidden) throw new DomainException("Sản phẩm đã ngừng bán."); // Quy tắc 3
        var items = await cart.GetAsync(userId, ct);
        items[c.ProductId] = Math.Min(items.GetValueOrDefault(c.ProductId) + c.Quantity, 99);
        await cart.SaveAsync(userId, items, ct);
        return await CartBuilder.BuildAsync(items, products, ct);
    }
}

public sealed record UpdateCartItemCommand(Guid ProductId, int Quantity) : ICommand<CartDto>;

public sealed class UpdateCartItemCommandValidator : AbstractValidator<UpdateCartItemCommand>
{
    public UpdateCartItemCommandValidator() =>
        RuleFor(x => x.Quantity).InclusiveBetween(1, 99).WithMessage("Số lượng từ 1 đến 99.");
}

public sealed class UpdateCartItemCommandHandler(ICurrentUser user, ICartStore cart, IProductRepository products)
    : ICommandHandler<UpdateCartItemCommand, CartDto>
{
    public async ValueTask<CartDto> Handle(UpdateCartItemCommand c, CancellationToken ct)
    {
        var userId = user.RequireUserId();
        var items = await cart.GetAsync(userId, ct);
        if (!items.ContainsKey(c.ProductId)) throw new NotFoundException("Sản phẩm không có trong giỏ.");
        items[c.ProductId] = c.Quantity;
        await cart.SaveAsync(userId, items, ct);
        return await CartBuilder.BuildAsync(items, products, ct);
    }
}

public sealed record RemoveCartItemCommand(Guid ProductId) : ICommand<CartDto>;

public sealed class RemoveCartItemCommandValidator : AbstractValidator<RemoveCartItemCommand>
{
    public RemoveCartItemCommandValidator() => RuleFor(x => x.ProductId).NotEmpty().WithMessage("Thiếu sản phẩm.");
}

public sealed class RemoveCartItemCommandHandler(ICurrentUser user, ICartStore cart, IProductRepository products)
    : ICommandHandler<RemoveCartItemCommand, CartDto>
{
    public async ValueTask<CartDto> Handle(RemoveCartItemCommand c, CancellationToken ct)
    {
        var userId = user.RequireUserId();
        var items = await cart.GetAsync(userId, ct);
        items.Remove(c.ProductId);
        await cart.SaveAsync(userId, items, ct);
        return await CartBuilder.BuildAsync(items, products, ct);
    }
}
