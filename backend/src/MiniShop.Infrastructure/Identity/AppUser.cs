using Microsoft.AspNetCore.Identity;

namespace MiniShop.Infrastructure.Identity;

/// <summary>
/// Người dùng ASP.NET Core Identity (khoá Guid). Nằm ở Infrastructure vì gắn với Identity framework;
/// Domain chỉ biết <c>CustomerId</c> (Guid).
/// </summary>
public sealed class AppUser : IdentityUser<Guid>
{
    public const int FullNameMaxLength = 100;

    public AppUser() => Id = Guid.CreateVersion7();

    /// <summary>Họ tên hiển thị (F5).</summary>
    public string FullName { get; set; } = string.Empty;
}
