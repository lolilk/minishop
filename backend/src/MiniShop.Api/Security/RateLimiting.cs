using System.ComponentModel.DataAnnotations;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace MiniShop.Api.Security;

/// <summary>Giới hạn số lần gọi <c>POST /auth/login</c> trên mỗi IP (mục <c>RateLimiting:Login</c>).</summary>
public sealed class LoginRateLimitOptions
{
    public const string SectionName = "RateLimiting:Login";

    [Range(1, 10_000)]
    public int PermitLimit { get; init; } = 5;

    [Range(1, 3600)]
    public int WindowSeconds { get; init; } = 60;
}

/// <summary>
/// Giới hạn số lần gọi <c>POST /auth/register</c> trên mỗi IP (mục <c>RateLimiting:Register</c>). Register báo
/// "email đã tồn tại" (yêu cầu T2.6) nên phải chặn việc dò hàng loạt email (OWASP A07).
/// </summary>
public sealed class RegisterRateLimitOptions
{
    public const string SectionName = "RateLimiting:Register";

    [Range(1, 10_000)]
    public int PermitLimit { get; init; } = 10;

    [Range(1, 3600)]
    public int WindowSeconds { get; init; } = 600;
}

/// <summary>
/// Giới hạn số lần bắt đầu đăng nhập Google <c>GET /auth/google</c> trên mỗi IP (mục <c>RateLimiting:ExternalLogin</c>,
/// N11). Bucket riêng với login mật khẩu: khách vừa gõ sai mật khẩu vẫn chuyển sang Google được.
/// </summary>
public sealed class ExternalLoginRateLimitOptions
{
    public const string SectionName = "RateLimiting:ExternalLogin";

    [Range(1, 10_000)]
    public int PermitLimit { get; init; } = 10;

    [Range(1, 3600)]
    public int WindowSeconds { get; init; } = 60;
}

/// <summary>
/// Giới hạn số lần nhập mã OTP <c>POST /auth/register/verify</c> trên mỗi IP (mục <c>RateLimiting:VerifyRegistration</c>).
/// Mỗi đăng ký chờ đã có giới hạn số lần sai riêng; bucket này chặn một IP dò mã của nhiều đăng ký cùng lúc.
/// </summary>
public sealed class VerifyRegistrationRateLimitOptions
{
    public const string SectionName = "RateLimiting:VerifyRegistration";

    [Range(1, 10_000)]
    public int PermitLimit { get; init; } = 30;

    [Range(1, 3600)]
    public int WindowSeconds { get; init; } = 600;
}

internal static class RateLimiting
{
    public const string LoginPolicy = "login";
    public const string RegisterPolicy = "register";
    public const string ExternalLoginPolicy = "external-login";
    public const string VerifyRegistrationPolicy = "verify-registration";

    /// <summary>
    /// Policy <see cref="LoginPolicy"/> và <see cref="RegisterPolicy"/>: fixed window theo IP, không xếp hàng. Vượt giới
    /// hạn → 429 ProblemDetails kèm <c>Retry-After</c>. Login kết hợp với lockout của Identity (khoá tài khoản sau 5 lần
    /// sai) để chống dò mật khẩu; register chống dò email đã đăng ký.
    /// </summary>
    /// <remarks>
    /// IP lấy từ <c>Connection.RemoteIpAddress</c> SAU <c>UseForwardedHeaders</c> (<see cref="ProxyForwardedHeaders"/>):
    /// sau nginx là IP client thật, không phải IP của proxy (nếu không mọi người dùng chung một bucket).
    /// </remarks>
    public static IServiceCollection AddApiRateLimiting(this IServiceCollection services)
    {
        services.AddOptions<LoginRateLimitOptions>()
            .BindConfiguration(LoginRateLimitOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<RegisterRateLimitOptions>()
            .BindConfiguration(RegisterRateLimitOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<ExternalLoginRateLimitOptions>()
            .BindConfiguration(ExternalLoginRateLimitOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<VerifyRegistrationRateLimitOptions>()
            .BindConfiguration(VerifyRegistrationRateLimitOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = WriteRejectionAsync;
            options.AddPolicy(LoginPolicy, context =>
            {
                var limits = context.RequestServices.GetRequiredService<IOptions<LoginRateLimitOptions>>().Value;
                return PerIpFixedWindow(context, limits.PermitLimit, limits.WindowSeconds);
            });
            options.AddPolicy(RegisterPolicy, context =>
            {
                var limits = context.RequestServices.GetRequiredService<IOptions<RegisterRateLimitOptions>>().Value;
                return PerIpFixedWindow(context, limits.PermitLimit, limits.WindowSeconds);
            });
            options.AddPolicy(ExternalLoginPolicy, context =>
            {
                var limits = context.RequestServices.GetRequiredService<IOptions<ExternalLoginRateLimitOptions>>().Value;
                return PerIpFixedWindow(context, limits.PermitLimit, limits.WindowSeconds);
            });
            options.AddPolicy(VerifyRegistrationPolicy, context =>
            {
                var limits = context.RequestServices.GetRequiredService<IOptions<VerifyRegistrationRateLimitOptions>>().Value;
                return PerIpFixedWindow(context, limits.PermitLimit, limits.WindowSeconds);
            });
        });

        return services;
    }

    private static RateLimitPartition<string> PerIpFixedWindow(HttpContext context, int permitLimit, int windowSeconds) =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permitLimit,
                Window = TimeSpan.FromSeconds(windowSeconds),
                QueueLimit = 0,
            });

    private static async ValueTask WriteRejectionAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        var http = context.HttpContext;
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            http.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        var problems = http.RequestServices.GetRequiredService<IProblemDetailsService>();
        await problems.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status429TooManyRequests,
                Title = "Quá nhiều yêu cầu, vui lòng thử lại sau",
            },
        });
    }
}
