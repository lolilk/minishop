namespace MiniShop.Api.Security;

/// <summary>
/// Cookie chứa refresh token. HttpOnly (JS không đọc được → chống XSS lấy token), Secure, SameSite=Strict
/// (chống CSRF), Path=/api/v1/auth (chỉ gửi kèm các route auth).
/// </summary>
internal static class RefreshTokenCookie
{
    public const string Name = "ms_refresh";
    public const string Path = "/api/v1/auth";

    public static string? Read(HttpRequest request) => request.Cookies[Name];

    public static void Append(HttpResponse response, string token, DateTimeOffset expiresAt) =>
        response.Cookies.Append(Name, token, Options(expiresAt));

    /// <summary>
    /// Xoá cookie: trình duyệt chỉ xoá khi Name + Path (+ Domain) khớp cookie đã đặt, nên dùng lại đúng các thuộc tính
    /// (Delete đặt giá trị rỗng và Expires = 1970).
    /// </summary>
    public static void Delete(HttpResponse response) =>
        response.Cookies.Delete(Name, Options(expiresAt: null));

    private static CookieOptions Options(DateTimeOffset? expiresAt) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        Path = Path,
        Expires = expiresAt,
        IsEssential = true,
    };
}
