using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MiniShop.Infrastructure.Identity;

namespace MiniShop.Infrastructure.Persistence.Seed;

/// <summary>
/// Seed idempotent: chạy lại nhiều lần không nhân đôi dữ liệu.
/// Role/user kiểm tra theo tên/email; catalog chỉ seed khi bảng danh mục còn trống (1 lần SaveChanges = 1 transaction).
/// User được tạo qua <see cref="UserManager{TUser}"/> để mật khẩu băm đúng chuẩn Identity.
/// </summary>
/// <remarks>
/// Ngoài Development: admin còn dùng <see cref="SeedOptions.SampleAdminPassword"/> (công khai trong <c>.env.example</c>)
/// → log Warning, hoặc dừng khởi động nếu <see cref="SeedOptions.RequireStrongAdminPassword"/>. Admin được tạo từ lần
/// chạy demo trước mà nay cấu hình <c>Seed__AdminPassword</c> khác mẫu → mật khẩu mẫu được thay bằng giá trị cấu hình
/// (chỉ khi tài khoản VẪN còn mật khẩu mẫu, không bao giờ ghi đè mật khẩu người dùng tự đặt).
/// </remarks>
internal sealed partial class DataSeeder(
    AppDbContext db,
    UserManager<AppUser> userManager,
    RoleManager<IdentityRole<Guid>> roleManager,
    IOptions<SeedOptions> options,
    IHostEnvironment environment,
    ILogger<DataSeeder> logger)
{
    public async Task SeedAsync(CancellationToken ct)
    {
        foreach (var role in new[] { AppRoles.Admin, AppRoles.Customer })
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                EnsureSucceeded(await roleManager.CreateAsync(new IdentityRole<Guid>(role) { Id = Guid.CreateVersion7() }), $"tạo role {role}");
                LogCreated("role", role);
            }
        }

        var seed = options.Value;
        var guardSamplePassword = !environment.IsDevelopment();
        if (guardSamplePassword && seed.RequireStrongAdminPassword && IsSampleAdminPassword(seed.AdminPassword))
        {
            // Chặn TRƯỚC khi tạo tài khoản: không để lại admin có mật khẩu công khai.
            throw SampleAdminPasswordRejected(seed.AdminEmail);
        }

        var admin = await EnsureUserAsync(seed.AdminEmail, "Quản trị viên", seed.AdminPassword, nameof(SeedOptions.AdminPassword), AppRoles.Admin);
        if (guardSamplePassword)
        {
            await GuardSampleAdminPasswordAsync(admin, seed);
        }

        await EnsureUserAsync(seed.CustomerEmail, "Khách hàng mẫu", seed.CustomerPassword, nameof(SeedOptions.CustomerPassword), AppRoles.Customer);

        await SeedCatalogAsync(ct);
    }

    private async Task<AppUser> EnsureUserAsync(string email, string fullName, string? password, string passwordKey, string role)
    {
        var user = await userManager.FindByEmailAsync(email);
        if (user is null)
        {
            if (string.IsNullOrWhiteSpace(password))
            {
                throw new InvalidOperationException(
                    $"Thiếu mật khẩu seed cho {email}: đặt biến môi trường {SeedOptions.SectionName}__{passwordKey}.");
            }

            user = new AppUser { UserName = email, Email = email, FullName = fullName, EmailConfirmed = true };
            EnsureSucceeded(await userManager.CreateAsync(user, password), $"tạo user {email}");
            LogCreated("user", email);
        }
        else if (string.IsNullOrWhiteSpace(user.FullName))
        {
            // User seed từ trước migration thêm cột full_name (default ''): điền tên mặc định, không ghi đè tên đã có.
            user.FullName = fullName;
            EnsureSucceeded(await userManager.UpdateAsync(user), $"cập nhật họ tên cho {email}");
            LogUpdated("user", email);
        }

        if (!await userManager.IsInRoleAsync(user, role))
        {
            EnsureSucceeded(await userManager.AddToRoleAsync(user, role), $"gán role {role} cho {email}");
        }

        return user;
    }

    /// <summary>Kiểm mật khẩu THẬT của tài khoản (không chỉ giá trị cấu hình): bắt cả admin seed từ lần chạy trước.</summary>
    private async Task GuardSampleAdminPasswordAsync(AppUser admin, SeedOptions seed)
    {
        if (!await userManager.CheckPasswordAsync(admin, SeedOptions.SampleAdminPassword))
        {
            return;
        }

        var configured = seed.AdminPassword;
        if (!string.IsNullOrWhiteSpace(configured) && !IsSampleAdminPassword(configured))
        {
            // Kiểm policy TRƯỚC khi gỡ mật khẩu cũ: mật khẩu mới không hợp lệ thì admin vẫn giữ mật khẩu cũ.
            foreach (var validator in userManager.PasswordValidators)
            {
                EnsureSucceeded(await validator.ValidateAsync(userManager, admin, configured), $"kiểm mật khẩu mới cho {admin.Email}");
            }

            EnsureSucceeded(await userManager.RemovePasswordAsync(admin), $"gỡ mật khẩu mẫu của {admin.Email}");
            EnsureSucceeded(await userManager.AddPasswordAsync(admin, configured), $"đặt mật khẩu cấu hình cho {admin.Email}");
            LogSampleAdminPasswordReplaced(admin.Email!);
            return;
        }

        if (seed.RequireStrongAdminPassword)
        {
            throw SampleAdminPasswordRejected(admin.Email!);
        }

        LogSampleAdminPasswordInUse(admin.Email!, environment.EnvironmentName);
    }

    private static bool IsSampleAdminPassword(string? password) =>
        string.Equals(password?.Trim(), SeedOptions.SampleAdminPassword, StringComparison.Ordinal);

    private static InvalidOperationException SampleAdminPasswordRejected(string email) => new(
        $"Tài khoản {email} đang dùng mật khẩu mẫu công khai của .env.example. Đặt biến môi trường "
        + $"{SeedOptions.SectionName}__{nameof(SeedOptions.AdminPassword)} bằng mật khẩu riêng (hoặc bỏ "
        + $"{SeedOptions.SectionName}__{nameof(SeedOptions.RequireStrongAdminPassword)}=true nếu chỉ chạy demo).");

    private async Task SeedCatalogAsync(CancellationToken ct)
    {
        if (await db.Categories.AnyAsync(ct))
        {
            LogSkipped("catalog");
            return;
        }

        var (categories, products) = CatalogSeedData.Build();
        db.Categories.AddRange(categories);
        db.Products.AddRange(products);
        await db.SaveChangesAsync(ct);
        LogCatalogSeeded(categories.Count, products.Count);
    }

    private static void EnsureSucceeded(IdentityResult result, string action)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"Seed lỗi khi {action}: {string.Join("; ", result.Errors.Select(e => e.Description))}");
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Seed: created {Kind} {Name}")]
    private partial void LogCreated(string kind, string name);

    [LoggerMessage(Level = LogLevel.Information, Message = "Seed: filled missing full name of {Kind} {Name}")]
    private partial void LogUpdated(string kind, string name);

    // Không log giá trị mật khẩu — chỉ email tài khoản và tên biến cần đặt.
    [LoggerMessage(Level = LogLevel.Warning, Message = "Seed: admin account {Email} still uses the PUBLIC sample password from .env.example in environment {Environment}. Set Seed__AdminPassword to a private value (Seed__RequireStrongAdminPassword=true refuses to start instead)")]
    private partial void LogSampleAdminPasswordInUse(string email, string environment);

    [LoggerMessage(Level = LogLevel.Information, Message = "Seed: replaced the sample password of admin account {Email} with the configured Seed__AdminPassword")]
    private partial void LogSampleAdminPasswordReplaced(string email);

    [LoggerMessage(Level = LogLevel.Information, Message = "Seed: {Part} already present, skipped")]
    private partial void LogSkipped(string part);

    [LoggerMessage(Level = LogLevel.Information, Message = "Seed: inserted {Categories} categories and {Products} products")]
    private partial void LogCatalogSeeded(int categories, int products);
}
