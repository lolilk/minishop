using Mediator;
using MiniShop.Application.Abstractions;

namespace MiniShop.Application.Features.Auth.Commands;

/// <summary>
/// F7 — Đăng xuất: thu hồi refresh token hiện tại (cả family của phiên đó). Idempotent: không có token hoặc token lạ
/// / đã thu hồi vẫn thành công, tầng Api luôn xoá cookie.
/// </summary>
/// <remarks>
/// Cố ý không có validator: token đọc từ cookie (không phải input của form), thiếu hoặc lạ cũng không phải lỗi dữ liệu
/// (400) — đăng xuất luôn thành công.
/// </remarks>
public sealed record LogoutCommand(string? RefreshToken) : ICommand
{
    public override string ToString() => nameof(LogoutCommand); // không in token
}

public sealed class LogoutCommandHandler(IRefreshTokenService refreshTokens) : ICommandHandler<LogoutCommand>
{
    public async ValueTask<Unit> Handle(LogoutCommand command, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(command.RefreshToken))
        {
            await refreshTokens.RevokeFamilyAsync(command.RefreshToken, cancellationToken);
        }

        return Unit.Value;
    }
}
