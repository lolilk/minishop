using FluentValidation;
using Mediator;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;

namespace MiniShop.Application.Features.Auth.Commands;

/// <summary>F6 — Đăng nhập bằng email + mật khẩu: phát access token (JWT) và refresh token (family mới).</summary>
public sealed record LoginCommand(string Email, string Password) : ICommand<LoginResult>
{
    public override string ToString() => $"{nameof(LoginCommand)} {{ Email = {Email} }}"; // không in mật khẩu
}

/// <summary>
/// Kết quả đăng nhập. Tầng Api trả <see cref="AccessToken"/> trong body và đặt <see cref="RefreshToken"/> vào
/// cookie HttpOnly — refresh token không bao giờ nằm trong body.
/// </summary>
public sealed record LoginResult(AuthenticatedUser User, AccessToken AccessToken, IssuedRefreshToken RefreshToken)
{
    public override string ToString() => $"{nameof(LoginResult)} {{ UserId = {User.Id} }}"; // không in token
}

public sealed class LoginCommandValidator : AbstractValidator<LoginCommand>
{
    public LoginCommandValidator()
    {
        // Chỉ kiểm có nhập; không áp policy mật khẩu khi đăng nhập (policy có thể đổi sau khi user đã đăng ký).
        RuleFor(x => x.Email).NotEmpty().WithMessage("Vui lòng nhập email.");
        RuleFor(x => x.Password).NotEmpty().WithMessage("Vui lòng nhập mật khẩu.");
    }
}

public sealed class LoginCommandHandler(IIdentityService identity, ITokenService tokens, IRefreshTokenService refreshTokens)
    : ICommandHandler<LoginCommand, LoginResult>
{
    public async ValueTask<LoginResult> Handle(LoginCommand command, CancellationToken cancellationToken)
    {
        var user = await identity.CheckCredentialsAsync(command.Email.Trim(), command.Password, cancellationToken)
            ?? throw new AuthenticationFailedException();

        var accessToken = tokens.CreateAccessToken(user);
        var refreshToken = await refreshTokens.IssueAsync(user.Id, cancellationToken);
        return new LoginResult(user, accessToken, refreshToken);
    }
}
