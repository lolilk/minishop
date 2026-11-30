using Mediator;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;

namespace MiniShop.Application.Features.Auth.Commands;

/// <summary>
/// Làm mới phiên bằng refresh token (đọc từ cookie ở tầng Api): thu hồi token cũ, phát access token + refresh token
/// mới cùng family. Mọi trường hợp không hợp lệ (thiếu, lạ, hết hạn, đã thu hồi, reuse, user không còn tồn tại) đều ném
/// <see cref="AuthenticationFailedException"/> với mã <see cref="AuthenticationFailedException.InvalidRefreshToken"/>.
/// </summary>
/// <remarks>
/// Cố ý không có validator: thiếu cookie là "chưa xác thực" (401), không phải "dữ liệu không hợp lệ" (400).
/// </remarks>
public sealed record RefreshTokenCommand(string? RefreshToken) : ICommand<RefreshTokenResult>
{
    public override string ToString() => nameof(RefreshTokenCommand); // không in token
}

/// <summary>Kết quả refresh: cùng dạng với đăng nhập (access token trong body, refresh token vào cookie).</summary>
public sealed record RefreshTokenResult(AuthenticatedUser User, AccessToken AccessToken, IssuedRefreshToken RefreshToken)
{
    public override string ToString() => $"{nameof(RefreshTokenResult)} {{ UserId = {User.Id} }}"; // không in token
}

public sealed class RefreshTokenCommandHandler(IIdentityService identity, ITokenService tokens, IRefreshTokenService refreshTokens)
    : ICommandHandler<RefreshTokenCommand, RefreshTokenResult>
{
    public async ValueTask<RefreshTokenResult> Handle(RefreshTokenCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.RefreshToken))
        {
            throw Invalid();
        }

        var rotated = await refreshTokens.RotateAsync(command.RefreshToken, cancellationToken) ?? throw Invalid();

        // Lockout do đăng nhập sai KHÔNG chặn refresh (nếu không, ai biết email cũng đá được nạn nhân ra khỏi phiên).
        var user = await identity.FindUserAsync(rotated.UserId, cancellationToken);
        if (user is null)
        {
            // Tài khoản không còn tồn tại: huỷ luôn phiên vừa xoay vòng.
            await refreshTokens.RevokeFamilyAsync(rotated.Token.Token, cancellationToken);
            throw Invalid();
        }

        return new RefreshTokenResult(user, tokens.CreateAccessToken(user), rotated.Token);
    }

    private static AuthenticationFailedException Invalid() => new(AuthenticationFailedException.InvalidRefreshToken);
}
