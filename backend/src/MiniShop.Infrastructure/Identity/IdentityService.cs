using Microsoft.AspNetCore.Identity;
using MiniShop.Application.Abstractions;
using MiniShop.Infrastructure.Persistence;

namespace MiniShop.Infrastructure.Identity;

/// <summary><see cref="IIdentityService"/> trên <see cref="UserManager{TUser}"/> (băm mật khẩu, policy, lockout của Identity).</summary>
internal sealed class IdentityService(UserManager<AppUser> userManager, AppDbContext db) : IIdentityService
{
    // Tên property của RegisterCommand — Api đổi sang camelCase để FE gắn lỗi đúng ô.
    private const string _emailField = "Email";
    private const string _passwordField = "Password";

    // Hash giả dựng một lần (cùng thuật toán/số vòng lặp với hash thật) để nhánh "email không tồn tại" vẫn tốn
    // một phép verify PBKDF2 như nhánh sai mật khẩu → không dò được email qua thời gian phản hồi.
    private static string? _dummyPasswordHash;

    public async Task<bool> IsEmailTakenAsync(string email, CancellationToken cancellationToken) =>
        await userManager.FindByEmailAsync(email) is not null;

    public async Task<IReadOnlyList<string>> ValidatePasswordAsync(string password, CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        var probe = new AppUser();
        foreach (var validator in userManager.PasswordValidators)
        {
            var result = await validator.ValidateAsync(userManager, probe, password);
            errors.AddRange(result.Errors.Select(e => e.Description));
        }

        return errors;
    }

    public string HashPassword(string password) => userManager.PasswordHasher.HashPassword(new AppUser(), password);

    public async Task<RegistrationResult> RegisterCustomerAsync(NewCustomer customer, CancellationToken cancellationToken)
    {
        // Mật khẩu đã qua policy ở RegisterCommandValidator và đã băm lúc đăng ký → gán hash, tạo user không kèm mật khẩu
        // (CreateAsync(user) vẫn chạy user validator: email trùng/không hợp lệ). EmailConfirmed chỉ true khi đã qua OTP.
        var user = new AppUser
        {
            UserName = customer.Email,
            Email = customer.Email,
            EmailConfirmed = customer.EmailConfirmed,
            FullName = customer.FullName,
            PasswordHash = customer.PasswordHash,
        };

        // Tạo user + gán role là 2 lần SaveChanges của UserManager: gói trong 1 transaction để không còn user "mồ côi" thiếu role.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var created = await userManager.CreateAsync(user);
        if (!created.Succeeded)
        {
            return RegistrationResult.Failure([.. created.Errors.Select(ToFieldError)]);
        }

        var roleAdded = await userManager.AddToRoleAsync(user, AppRoles.Customer);
        if (!roleAdded.Succeeded)
        {
            throw new InvalidOperationException(
                "Không gán được role Customer: " + string.Join("; ", roleAdded.Errors.Select(e => e.Code)));
        }

        await transaction.CommitAsync(cancellationToken);
        return RegistrationResult.Success(new AuthenticatedUser(user.Id, customer.Email, user.FullName, [AppRoles.Customer]));
    }

    public async Task<AuthenticatedUser?> CheckCredentialsAsync(string email, string password, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByEmailAsync(email);
        if (user is null)
        {
            VerifyAgainstDummyHash(password);
            return null;
        }

        if (await userManager.IsLockedOutAsync(user))
        {
            return null;
        }

        if (!await userManager.CheckPasswordAsync(user, password))
        {
            await userManager.AccessFailedAsync(user); // đủ MaxFailedAccessAttempts lần → khoá tạm
            return null;
        }

        if (await userManager.GetAccessFailedCountAsync(user) > 0)
        {
            await userManager.ResetAccessFailedCountAsync(user);
        }

        var roles = await userManager.GetRolesAsync(user);
        return new AuthenticatedUser(user.Id, user.Email ?? email, user.FullName, [.. roles]);
    }

    public async Task<AuthenticatedUser?> FindUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        // Không xét lockout (xem IIdentityService.FindUserAsync): lockout do đăng nhập sai không được cắt phiên đang chạy.
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return null;
        }

        var roles = await userManager.GetRolesAsync(user);
        return new AuthenticatedUser(user.Id, user.Email ?? string.Empty, user.FullName, [.. roles]);
    }

    public async Task<UserAccount?> FindByExternalLoginAsync(string provider, string providerKey, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByLoginAsync(provider, providerKey);
        return user is null ? null : await ToAccountAsync(user);
    }

    public async Task<UserAccount?> FindByEmailAsync(string email, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByEmailAsync(email);
        return user is null ? null : await ToAccountAsync(user);
    }

    public async Task<bool> AddExternalLoginAsync(Guid userId, ExternalLogin login, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return false;
        }

        var added = await userManager.AddLoginAsync(user, new UserLoginInfo(login.Provider, login.ProviderKey, login.Provider));
        return added.Succeeded;
    }

    public async Task<AuthenticatedUser?> CreateExternalCustomerAsync(NewExternalCustomer customer, CancellationToken cancellationToken)
    {
        var user = new AppUser
        {
            UserName = customer.Email,
            Email = customer.Email,
            EmailConfirmed = customer.EmailConfirmed,
            FullName = customer.FullName,
        };

        // Tạo user (không mật khẩu) + role + login là 3 lần SaveChanges của UserManager: gói trong 1 transaction.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var created = await userManager.CreateAsync(user);
        if (!created.Succeeded)
        {
            return null; // vd. email vừa bị request khác đăng ký (đường đua) → handler trả Failed
        }

        var roleAdded = await userManager.AddToRoleAsync(user, AppRoles.Customer);
        if (!roleAdded.Succeeded)
        {
            throw new InvalidOperationException(
                "Không gán được role Customer: " + string.Join("; ", roleAdded.Errors.Select(e => e.Code)));
        }

        var loginAdded = await userManager.AddLoginAsync(
            user, new UserLoginInfo(customer.Login.Provider, customer.Login.ProviderKey, customer.Login.Provider));
        if (!loginAdded.Succeeded)
        {
            return null; // login đã thuộc tài khoản khác (đường đua) → rollback khi dispose transaction
        }

        await transaction.CommitAsync(cancellationToken);
        return new AuthenticatedUser(user.Id, customer.Email, user.FullName, [AppRoles.Customer]);
    }

    private async Task<UserAccount> ToAccountAsync(AppUser user)
    {
        var roles = await userManager.GetRolesAsync(user);
        return new UserAccount(
            new AuthenticatedUser(user.Id, user.Email ?? string.Empty, user.FullName, [.. roles]),
            IsAdmin: roles.Contains(AppRoles.Admin),
            IsCustomer: roles.Contains(AppRoles.Customer),
            IsLockedOut: await userManager.IsLockedOutAsync(user));
    }

    private void VerifyAgainstDummyHash(string password)
    {
        var probe = new AppUser();
        _dummyPasswordHash ??= userManager.PasswordHasher.HashPassword(probe, Guid.NewGuid().ToString("N"));
        _ = userManager.PasswordHasher.VerifyHashedPassword(probe, _dummyPasswordHash, password);
    }

    private static FieldError ToFieldError(IdentityError error) =>
        new(error.Code.StartsWith("Password", StringComparison.Ordinal) ? _passwordField : _emailField, error.Description);
}
