using Mediator;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;

namespace MiniShop.Application.Features.ShoppingCart.Commands;

/// <summary>F9 — Xoá cả giỏ của người dùng đang đăng nhập. Idempotent.</summary>
/// <remarks>
/// Cố ý không có validator: command không mang dữ liệu người dùng nhập (chủ giỏ lấy từ JWT qua <see cref="ICurrentUser"/>).
/// </remarks>
public sealed record ClearCartCommand : ICommand;

public sealed class ClearCartCommandHandler(ICurrentUser currentUser, ICartStore store) : ICommandHandler<ClearCartCommand>
{
    public async ValueTask<Unit> Handle(ClearCartCommand command, CancellationToken cancellationToken)
    {
        await store.ClearAsync(currentUser.RequireUserId(), cancellationToken);
        return Unit.Value;
    }
}
