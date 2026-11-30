using FluentValidation;
using Mediator;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;

namespace MiniShop.Application.Features.ShoppingCart.Commands;

/// <summary>
/// F9 — Đặt số lượng (1–99) cho một dòng ĐÃ có trong giỏ. Dòng không có → 404 (không tạo dòng mới: thêm sản phẩm phải
/// qua <see cref="AddCartItemCommand"/>, nơi kiểm tra sản phẩm còn bán). Muốn bỏ dòng dùng <see cref="RemoveCartItemCommand"/>.
/// </summary>
/// <remarks>
/// Không kiểm lại sản phẩm còn bán: dòng đã "không còn bán" vẫn đổi được số lượng (vô hại — đặt hàng vẫn bị chặn ở T4.2).
/// </remarks>
public sealed record UpdateCartItemQuantityCommand(Guid ProductId, int Quantity) : ICommand<CartDto>;

public sealed class UpdateCartItemQuantityCommandValidator : AbstractValidator<UpdateCartItemQuantityCommand>
{
    public UpdateCartItemQuantityCommandValidator()
    {
        RuleFor(x => x.ProductId).ValidCartProductId();
        RuleFor(x => x.Quantity).ValidCartQuantity();
    }
}

public sealed class UpdateCartItemQuantityCommandHandler(ICurrentUser currentUser, ICartStore store, ICartQueries queries)
    : ICommandHandler<UpdateCartItemQuantityCommand, CartDto>
{
    public async ValueTask<CartDto> Handle(UpdateCartItemQuantityCommand command, CancellationToken cancellationToken)
    {
        var userId = currentUser.RequireUserId();
        if (!await store.UpdateQuantityAsync(userId, command.ProductId, command.Quantity, cancellationToken))
        {
            throw new NotFoundException("CartItem", command.ProductId);
        }

        return await CartView.LoadAsync(store, queries, userId, cancellationToken);
    }
}
