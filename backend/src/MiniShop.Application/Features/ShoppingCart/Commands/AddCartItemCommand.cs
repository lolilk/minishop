using FluentValidation;
using Mediator;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;

namespace MiniShop.Application.Features.ShoppingCart.Commands;

/// <summary>
/// F8 — Thêm sản phẩm vào giỏ: cộng <see cref="Quantity"/> vào dòng sẵn có (hoặc tạo dòng). Quy tắc 3: sản phẩm không
/// tồn tại, đang ẩn hoặc đã xoá → 404 giống hệt <c>GET /products/{id}</c> (không lộ "đang ẩn"). Vượt 99/dòng hoặc
/// 50 dòng/giỏ → 409 <c>cart.quantity_limit</c> / <c>cart.line_limit</c>, giỏ giữ nguyên.
/// </summary>
public sealed record AddCartItemCommand(Guid ProductId, int Quantity = 1) : ICommand<CartDto>;

public sealed class AddCartItemCommandValidator : AbstractValidator<AddCartItemCommand>
{
    public AddCartItemCommandValidator()
    {
        RuleFor(x => x.ProductId).ValidCartProductId();
        RuleFor(x => x.Quantity).ValidCartQuantity();
    }
}

public sealed class AddCartItemCommandHandler(ICurrentUser currentUser, ICartStore store, ICartQueries queries)
    : ICommandHandler<AddCartItemCommand, CartDto>
{
    public async ValueTask<CartDto> Handle(AddCartItemCommand command, CancellationToken cancellationToken)
    {
        var userId = currentUser.RequireUserId();

        // Đọc THẲNG DB (không qua cache catalog): sản phẩm vừa bị ẩn phải bị chặn ngay.
        var products = await queries.GetProductsAsync([command.ProductId], cancellationToken);
        if (products is not [{ IsAvailable: true }])
        {
            throw new NotFoundException("Product", command.ProductId);
        }

        // Kiểm giới hạn + cộng dồn + gia hạn TTL trong MỘT lệnh nguyên tử ở kho → hai request song song không ghi đè nhau.
        var result = await store.AddAsync(userId, command.ProductId, command.Quantity, CartRules.Limits, cancellationToken);
        return result.Outcome switch
        {
            CartAddOutcome.Added => await CartView.LoadAsync(store, queries, userId, cancellationToken),
            CartAddOutcome.LineLimitReached => throw CartErrors.LineLimitReached(),
            CartAddOutcome.QuantityLimitExceeded => throw CartErrors.QuantityLimitExceeded(result.Quantity),
            _ => throw new InvalidOperationException($"Unexpected cart outcome {result.Outcome}."),
        };
    }
}
