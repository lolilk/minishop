using FluentValidation;
using Mediator;
using MiniShop.Application.Abstractions;

namespace MiniShop.Application.Features.Auth.Commands;

/// <summary>
/// N11 — Đăng nhập bằng tài khoản ngoài (Google), chỉ cho Customer. Tầng Api đã hoàn tất OAuth với provider và chỉ
/// chuyển xuống các thông tin đã xác thực: id phía provider, email, cờ <c>email_verified</c> và họ tên.
/// </summary>
/// <param name="Provider">Tên provider (vd. <c>Google</c>).</param>
/// <param name="ProviderKey">Id người dùng phía provider (claim <c>sub</c>), không đổi dù người dùng đổi email.</param>
/// <param name="Email">Email provider trả về; có thể thiếu.</param>
/// <param name="EmailVerified">Provider xác nhận email thuộc về người dùng (<c>email_verified</c>).</param>
/// <param name="FullName">Họ tên hiển thị provider trả về; có thể thiếu.</param>
public sealed record ExternalLoginCommand(string Provider, string ProviderKey, string? Email, bool EmailVerified, string? FullName)
    : ICommand<ExternalLoginResult>
{
    public const int ProviderMaxLength = 64;
    public const int ProviderKeyMaxLength = 256;

    // Không in email/họ tên/provider key (dữ liệu cá nhân) vào log của pipeline.
    public override string ToString() => $"{nameof(ExternalLoginCommand)} {{ Provider = {Provider} }}";
}

/// <summary>Lý do từ chối đăng nhập ngoài. Tầng Api đổi thành mã lỗi trên URL <c>/login?error=…</c>.</summary>
public enum ExternalLoginFailure
{
    /// <summary>Email trùng tài khoản không phải Customer (Admin): tài khoản quản trị không đăng nhập bằng Google.</summary>
    NotAllowed,

    /// <summary>Tài khoản đang bị khoá (lockout), từ chối như đăng nhập thường.</summary>
    LockedOut,

    /// <summary>Thiếu email, email chưa xác minh mà đã thuộc tài khoản khác, hoặc lỗi khi ghi (đường đua).</summary>
    Failed,
}

/// <summary>
/// Kết quả: thành công thì có <see cref="User"/> và <see cref="RefreshToken"/> (family mới, Api đặt vào cookie), thất bại
/// thì có <see cref="Failure"/>. Không có access token: SPA tự gọi <c>/auth/refresh</c> sau khi được chuyển về.
/// </summary>
public sealed record ExternalLoginResult(AuthenticatedUser? User, IssuedRefreshToken? RefreshToken, ExternalLoginFailure? Failure)
{
    public static ExternalLoginResult Success(AuthenticatedUser user, IssuedRefreshToken refreshToken) => new(user, refreshToken, null);

    public static ExternalLoginResult Fail(ExternalLoginFailure failure) => new(null, null, failure);

    public override string ToString() => Failure is { } failure
        ? $"{nameof(ExternalLoginResult)} {{ Failure = {failure} }}"
        : $"{nameof(ExternalLoginResult)} {{ UserId = {User?.Id} }}"; // không in token
}

/// <summary>
/// Chỉ chặn lỗi lập trình (Api phải luôn có provider và provider key). Thiếu email KHÔNG phải lỗi validation: đó là một
/// kết quả nghiệp vụ (<see cref="ExternalLoginFailure.Failed"/>) để Api chuyển hướng về trang đăng nhập, không trả 400.
/// </summary>
public sealed class ExternalLoginCommandValidator : AbstractValidator<ExternalLoginCommand>
{
    public ExternalLoginCommandValidator()
    {
        RuleFor(x => x.Provider).NotEmpty().MaximumLength(ExternalLoginCommand.ProviderMaxLength);
        RuleFor(x => x.ProviderKey).NotEmpty().MaximumLength(ExternalLoginCommand.ProviderKeyMaxLength);
    }
}

/// <summary>
/// Quy tắc N11 (Admin và tài khoản mua hàng tách riêng):
/// <list type="number">
/// <item>Đã gắn login (provider, key) trước đó → dùng tài khoản đó (vẫn kiểm Admin và lockout).</item>
/// <item>Chưa gắn, chưa có tài khoản với email → tạo Customer mới không mật khẩu.</item>
/// <item>Email trùng tài khoản không phải Customer (Admin) → <see cref="ExternalLoginFailure.NotAllowed"/>.</item>
/// <item>Email trùng Customer và <c>email_verified = true</c> → gắn login vào tài khoản đó; chưa xác minh →
/// <see cref="ExternalLoginFailure.Failed"/> (không cho người khác chiếm tài khoản bằng email chưa xác minh).</item>
/// <item>Tài khoản bị khoá → <see cref="ExternalLoginFailure.LockedOut"/>.</item>
/// </list>
/// </summary>
public sealed class ExternalLoginCommandHandler(IIdentityService identity, IRefreshTokenService refreshTokens)
    : ICommandHandler<ExternalLoginCommand, ExternalLoginResult>
{
    public async ValueTask<ExternalLoginResult> Handle(ExternalLoginCommand command, CancellationToken cancellationToken)
    {
        var login = new ExternalLogin(command.Provider, command.ProviderKey);

        var linked = await identity.FindByExternalLoginAsync(login.Provider, login.ProviderKey, cancellationToken);
        if (linked is not null)
        {
            return await SignInAsync(linked, cancellationToken);
        }

        var email = command.Email?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(email) || email.Length > RegisterCommand.EmailMaxLength)
        {
            return ExternalLoginResult.Fail(ExternalLoginFailure.Failed);
        }

        var existing = await identity.FindByEmailAsync(email, cancellationToken);
        if (existing is null)
        {
            var created = await identity.CreateExternalCustomerAsync(
                new NewExternalCustomer(FullNameOf(command.FullName, email), email, command.EmailVerified, login),
                cancellationToken);
            return created is null
                ? ExternalLoginResult.Fail(ExternalLoginFailure.Failed)
                : ExternalLoginResult.Success(created, await refreshTokens.IssueAsync(created.Id, cancellationToken));
        }

        // Admin kiểm TRƯỚC email_verified và lockout: tài khoản quản trị luôn nhận đúng một thông báo.
        if (existing.IsAdmin || !existing.IsCustomer)
        {
            return ExternalLoginResult.Fail(ExternalLoginFailure.NotAllowed);
        }

        if (!command.EmailVerified)
        {
            return ExternalLoginResult.Fail(ExternalLoginFailure.Failed);
        }

        if (existing.IsLockedOut)
        {
            return ExternalLoginResult.Fail(ExternalLoginFailure.LockedOut);
        }

        return await identity.AddExternalLoginAsync(existing.User.Id, login, cancellationToken)
            ? ExternalLoginResult.Success(existing.User, await refreshTokens.IssueAsync(existing.User.Id, cancellationToken))
            : ExternalLoginResult.Fail(ExternalLoginFailure.Failed);
    }

    private async Task<ExternalLoginResult> SignInAsync(UserAccount account, CancellationToken cancellationToken)
    {
        if (account.IsAdmin || !account.IsCustomer)
        {
            return ExternalLoginResult.Fail(ExternalLoginFailure.NotAllowed);
        }

        if (account.IsLockedOut)
        {
            return ExternalLoginResult.Fail(ExternalLoginFailure.LockedOut);
        }

        return ExternalLoginResult.Success(account.User, await refreshTokens.IssueAsync(account.User.Id, cancellationToken));
    }

    /// <summary>Họ tên từ provider (cắt theo giới hạn cột); thiếu thì lấy phần trước <c>@</c> của email.</summary>
    public static string FullNameOf(string? fullName, string email)
    {
        var name = fullName?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            var at = email.IndexOf('@', StringComparison.Ordinal);
            name = at > 0 ? email[..at] : email;
        }

        return name.Length <= RegisterCommand.FullNameMaxLength ? name : name[..RegisterCommand.FullNameMaxLength].TrimEnd();
    }
}
