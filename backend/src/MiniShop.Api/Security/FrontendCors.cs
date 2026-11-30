using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.Extensions.Options;
using MiniShop.Api.Middleware;

namespace MiniShop.Api.Security;

/// <summary>
/// Origin của SPA được phép gọi API từ trình duyệt (mục <c>Cors:AllowedOrigins</c>, biến môi trường
/// <c>Cors__AllowedOrigins__0</c>, <c>__1</c>…). Rỗng = không cho origin khác (triển khai cùng origin qua nginx).
/// </summary>
public sealed class FrontendCorsOptions
{
    public const string SectionName = "Cors";

    public string[] AllowedOrigins { get; init; } = [];

    /// <summary>Origin trong cấu hình phải là <c>scheme://host[:port]</c> http/https, không wildcard, không path.</summary>
    internal static bool IsValidOrigin(string? origin) =>
        Uri.TryCreate(origin, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && !uri.Host.Contains('*', StringComparison.Ordinal)
        && uri.AbsolutePath == "/" && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment)
        && string.IsNullOrEmpty(uri.UserInfo);

    /// <summary>So khớp header <c>Origin</c> với danh sách (không phân biệt hoa thường, bỏ <c>/</c> cuối).</summary>
    internal bool IsAllowed(string origin) =>
        AllowedOrigins.Any(allowed => string.Equals(Normalize(allowed), Normalize(origin), StringComparison.OrdinalIgnoreCase));

    private static string Normalize(string origin) => origin.Trim().TrimEnd('/');
}

internal static class FrontendCors
{
    public const string PolicyName = "frontend";

    /// <summary>
    /// CORS chỉ cho các origin trong <see cref="FrontendCorsOptions"/>, kèm <c>AllowCredentials</c> (cookie refresh
    /// token đi kèm request <c>withCredentials</c>). Không bao giờ <c>AllowAnyOrigin</c>: kết hợp với credentials thì
    /// bất kỳ trang nào cũng đọc được response có token. Cấu hình sai (wildcard, có path) → app dừng lúc khởi động.
    /// </summary>
    public static IServiceCollection AddFrontendCors(this IServiceCollection services)
    {
        services.AddOptions<FrontendCorsOptions>()
            .BindConfiguration(FrontendCorsOptions.SectionName)
            .Validate(
                options => options.AllowedOrigins.All(FrontendCorsOptions.IsValidOrigin),
                "Cors:AllowedOrigins chỉ nhận origin dạng scheme://host[:port] (http/https), không wildcard, không path.")
            .ValidateOnStart();

        services.AddCors();
        services.AddOptions<CorsOptions>()
            .Configure<IOptions<FrontendCorsOptions>>((cors, frontend) => cors.AddPolicy(PolicyName, policy => policy
                .WithOrigins([.. frontend.Value.AllowedOrigins.Select(o => o.Trim().TrimEnd('/'))])
                .AllowAnyHeader()
                .AllowAnyMethod()
                .AllowCredentials()
                .WithExposedHeaders(CorrelationIdMiddleware.HeaderName, "Location", "Retry-After")
                .SetPreflightMaxAge(TimeSpan.FromMinutes(10))));

        return services;
    }
}
