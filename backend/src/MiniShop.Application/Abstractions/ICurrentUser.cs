namespace MiniShop.Application.Abstractions;

/// <summary>
/// Người dùng của request hiện tại, lấy từ access token đã xác thực (Quy tắc 2: <c>CustomerId</c> luôn lấy từ đây,
/// không bao giờ từ body/query). Ngoài HTTP request (seed, job nền) thì là ẩn danh.
/// </summary>
public interface ICurrentUser
{
    /// <summary>Id người dùng (claim <c>sub</c>); <c>null</c> khi ẩn danh hoặc token không có <c>sub</c> hợp lệ.</summary>
    Guid? UserId { get; }

    /// <summary>Đã xác thực và có <see cref="UserId"/> hợp lệ.</summary>
    bool IsAuthenticated { get; }

    /// <summary>Người dùng đã xác thực có role này (claim <c>role</c>, vd. <c>Admin</c>, <c>Customer</c>).</summary>
    bool IsInRole(string role);
}
