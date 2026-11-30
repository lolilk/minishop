namespace MiniShop.Infrastructure.Persistence.Seed;

/// <summary>
/// Cấu hình seed (section <c>Seed</c>). Mật khẩu demo đọc từ biến môi trường
/// <c>Seed__AdminPassword</c> / <c>Seed__CustomerPassword</c>; giá trị mặc định chỉ có trong
/// <c>appsettings.Development.json</c>.
/// </summary>
public sealed class SeedOptions
{
    public const string SectionName = "Seed";

    /// <summary>
    /// Mật khẩu admin MẪU, công khai trong <c>.env.example</c> và <c>appsettings.Development.json</c> (test giữ hai nơi
    /// khớp hằng này). Ngoài Development, tài khoản admin còn dùng mật khẩu này → cảnh báo hoặc từ chối khởi động.
    /// </summary>
    public const string SampleAdminPassword = "Admin@123456";

    public string AdminEmail { get; set; } = "admin@minishop.local";
    public string? AdminPassword { get; set; }
    public string CustomerEmail { get; set; } = "customer@minishop.local";
    public string? CustomerPassword { get; set; }

    /// <summary>
    /// <c>Seed__RequireStrongAdminPassword=true</c>: ngoài Development, admin còn mật khẩu mẫu thì app KHÔNG khởi
    /// động. Mặc định <c>false</c> để demo compose "1 lệnh" với <c>.env.example</c> vẫn chạy (chỉ log Warning).
    /// </summary>
    public bool RequireStrongAdminPassword { get; set; }
}
