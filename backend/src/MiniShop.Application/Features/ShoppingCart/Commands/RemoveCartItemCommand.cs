using FluentValidation;
using Mediator;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;

namespace MiniShop.Application.Features.ShoppingCart.Commands;

/// <summary>F9 — Bỏ một dòng khỏi giỏ. Idempotent: dòng không có vẫn trả giỏ hiện tại (bấm "Xoá" hai lần không lỗi).</summary>
public sealed record RemoveCartItemCommand(Guid ProductId) : ICommand<CartDto>;

public sealed class RemoveCartItemCommandValidator : AbstractValidator<RemoveCartItemCommand>
{
    public RemoveCartItemCommandValidator() => RuleFor(x => x.ProductId).ValidCartProductId();
}

public sealed class RemoveCartItemCommandHandler(ICurrentUser currentUser, ICartStore store, ICartQueries queries)
    : ICommandHandler<RemoveCartItemCommand, CartDto>
{
    public async ValueTask<CartDto> Handle(RemoveCartItemCommand command, CancellationToken cancellationToken)
    {
        var userId = currentUser.RequireUserId();
        await store.RemoveAsync(userId, command.ProductId, cancellationToken);
        return await CartView.LoadAsync(store, queries, userId, cancellationToken);
    }
}
