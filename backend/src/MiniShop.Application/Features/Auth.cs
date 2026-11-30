using FluentValidation;
using Mediator;
using MiniShop.Domain;

namespace MiniShop.Application;

public sealed record RegisterCommand(string FullName, string Email, string Password) : ICommand<UserDto>;

public sealed class RegisterCommandValidator : AbstractValidator<RegisterCommand>
{
    public RegisterCommandValidator()
    {
        RuleFor(x => x.FullName).NotEmpty().WithMessage("Nhập họ tên.").MaximumLength(100).WithMessage("Họ tên tối đa 100 ký tự.");
        RuleFor(x => x.Email).NotEmpty().WithMessage("Nhập email.").EmailAddress().WithMessage("Email không hợp lệ.");
        RuleFor(x => x.Password).MinimumLength(8).WithMessage("Mật khẩu tối thiểu 8 ký tự.")
            .Matches("[A-Za-z]").WithMessage("Mật khẩu cần có chữ.")
            .Matches("[0-9]").WithMessage("Mật khẩu cần có số.");
    }
}

public sealed class RegisterCommandHandler(IAuthService auth) : ICommandHandler<RegisterCommand, UserDto>
{
    public async ValueTask<UserDto> Handle(RegisterCommand c, CancellationToken ct) =>
        await auth.RegisterAsync(c.FullName.Trim(), Email.Create(c.Email), c.Password, ct);
}

public sealed record LoginCommand(string Email, string Password) : ICommand<AuthResult>;

public sealed class LoginCommandValidator : AbstractValidator<LoginCommand>
{
    public LoginCommandValidator()
    {
        RuleFor(x => x.Email).NotEmpty().WithMessage("Nhập email.").EmailAddress().WithMessage("Email không hợp lệ.");
        RuleFor(x => x.Password).NotEmpty().WithMessage("Nhập mật khẩu.");
    }
}

public sealed class LoginCommandHandler(IAuthService auth) : ICommandHandler<LoginCommand, AuthResult>
{
    public async ValueTask<AuthResult> Handle(LoginCommand c, CancellationToken ct) =>
        await auth.LoginAsync(Email.Create(c.Email), c.Password, ct);
}

public sealed record RefreshTokenCommand(string RefreshToken) : ICommand<AuthResult>;

public sealed class RefreshTokenCommandValidator : AbstractValidator<RefreshTokenCommand>
{
    public RefreshTokenCommandValidator() => RuleFor(x => x.RefreshToken).NotEmpty().MaximumLength(200);
}

public sealed class RefreshTokenCommandHandler(IAuthService auth) : ICommandHandler<RefreshTokenCommand, AuthResult>
{
    public async ValueTask<AuthResult> Handle(RefreshTokenCommand c, CancellationToken ct) => await auth.RefreshAsync(c.RefreshToken, ct);
}

public sealed record LogoutCommand(string? RefreshToken) : ICommand;

public sealed class LogoutCommandValidator : AbstractValidator<LogoutCommand>
{
    public LogoutCommandValidator() => RuleFor(x => x.RefreshToken).MaximumLength(200);
}

public sealed class LogoutCommandHandler(IAuthService auth) : ICommandHandler<LogoutCommand>
{
    public async ValueTask<Unit> Handle(LogoutCommand c, CancellationToken ct)
    {
        await auth.LogoutAsync(c.RefreshToken, ct);
        return Unit.Value;
    }
}

public sealed record GetMeQuery : IQuery<UserDto>;

public sealed class GetMeQueryHandler(ICurrentUser user, IAuthService auth) : IQueryHandler<GetMeQuery, UserDto>
{
    public async ValueTask<UserDto> Handle(GetMeQuery q, CancellationToken ct) =>
        await auth.GetUserAsync(user.RequireUserId(), ct) ?? throw new UnauthorizedException("Bạn cần đăng nhập.");
}
