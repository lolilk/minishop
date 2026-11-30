using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Google;

namespace MiniShop.Api.Security;

/// <summary>Cấu hình đăng nhập Google (mục <c>Authentication:Google</c>). Secret chỉ từ biến môi trường/user-secrets.</summary>
public sealed class GoogleLoginOptions
{
    public const string SectionName = "Authentication:Google";

    public string? ClientId { get; init; }

    public string? ClientSecret { get; init; }

    /// <summary>Chỉ bật Google khi có đủ cả hai giá trị.</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);
}

/// <summary>
/// N11 — Đăng nhập bằng Google cho Customer: OAuth2 authorization code flow (kèm PKCE) do BACKEND điều hướng.
/// <list type="number">
/// <item><c>GET /api/v1/auth/google?returnUrl=…</c> → Challenge: 302 sang accounts.google.com (state + correlation cookie).</item>
/// <item>Google 302 về <see cref="CallbackPath"/>: handler Google (middleware xác thực) kiểm state/correlation, đổi code
/// lấy token, đọc userinfo, rồi đăng nhập vào cookie tạm <see cref="ExternalCookieScheme"/> và 302 sang
/// <see cref="CompletePath"/>.</item>
/// <item><see cref="CompletePath"/> đọc + xoá cookie tạm, gửi <c>ExternalLoginCommand</c>, đặt cookie refresh như login
/// thường rồi 302 về <c>returnUrl</c>. SPA tự gọi <c>/auth/refresh</c>.</item>
/// </list>
/// Thất bại ở bất kỳ bước nào → 302 về <c>/login?error=&lt;code&gt;</c>, không trả JSON (đây là điều hướng của trình duyệt).
/// </summary>
internal static partial class GoogleLogin
{
    public const string Scheme = GoogleDefaults.AuthenticationScheme;

    /// <summary>Cookie scheme tạm giữ danh tính Google giữa callback và bước hoàn tất (app không dùng cookie auth).</summary>
    public const string ExternalCookieScheme = "External";

    public const string ExternalCookieName = "ms_external";

    /// <summary>Phải khớp redirect URI đã khai ở Google Cloud Console (mặc định của handler là <c>/signin-google</c>).</summary>
    public const string CallbackPath = "/api/v1/auth/google/callback";

    public const string CompletePath = "/api/v1/auth/google/complete";

    /// <summary>Key trong <see cref="AuthenticationProperties.Items"/>: đi trong <c>state</c> (đã mã hoá) qua Google rồi quay về.</summary>
    public const string ReturnUrlItem = "returnUrl";

    /// <summary>Claim (do <see cref="AddGoogleLogin"/> map) cho biết Google đã xác minh email.</summary>
    public const string EmailVerifiedClaim = "email_verified";

    // Mã lỗi trên URL /login?error=… (FE hiển thị thông báo theo mã).
    public const string NotAllowedError = "google_not_allowed";
    public const string LockedOutError = "google_locked_out";
    public const string FailedError = "google_failed";

    private const int _maxReturnUrlLength = 2048;

    /// <summary>
    /// Cookie tạm luôn được đăng ký (endpoint hoàn tất dùng được kể cả khi Google tắt — khi đó chỉ chuyển về
    /// <c>/login?error=google_failed</c>). Handler Google chỉ đăng ký khi có <c>ClientId</c> và <c>ClientSecret</c>:
    /// thiếu thì app vẫn khởi động, <c>GET /auth/google</c> chuyển về <c>/login?error=google_failed</c>.
    /// </summary>
    public static IServiceCollection AddGoogleLogin(this IServiceCollection services, IConfiguration configuration)
    {
        var google = configuration.GetSection(GoogleLoginOptions.SectionName).Get<GoogleLoginOptions>() ?? new GoogleLoginOptions();

        var authentication = services.AddAuthentication()
            .AddCookie(ExternalCookieScheme, options =>
            {
                options.Cookie.Name = ExternalCookieName;
                options.Cookie.HttpOnly = true;
                // Lax (không Strict): cookie được ĐẶT ở callback — điều hướng mở đầu từ accounts.google.com — và phải
                // được GỬI ở bước 302 kế tiếp; chuỗi redirect có trang khác site nên Strict có thể bị trình duyệt chặn.
                options.Cookie.SameSite = SameSiteMode.Lax;
                // SameAsRequest: http://localhost (dev, compose) không có Secure; sau HTTPS thì có.
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.Cookie.Path = "/api/v1/auth/google";
                options.ExpireTimeSpan = TimeSpan.FromMinutes(5); // chỉ sống qua một vòng redirect
                options.SlidingExpiration = false;
            });

        if (!google.IsConfigured)
        {
            return services;
        }

        authentication.AddGoogle(Scheme, options =>
        {
            options.ClientId = google.ClientId!;
            options.ClientSecret = google.ClientSecret!;
            options.CallbackPath = CallbackPath;
            options.SignInScheme = ExternalCookieScheme;

            // Cookie correlation/nonce của handler mặc định SameSite=None + Secure-theo-request: trên http://localhost
            // Chrome bỏ cookie SameSite=None không Secure → callback báo "Correlation failed". Lax vẫn được gửi khi
            // Google điều hướng (GET, top-level) về callback.
            options.CorrelationCookie.SameSite = SameSiteMode.Lax;
            options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;

            // Handler mặc định map sub, email, name… nhưng không map email_verified (userinfo v3: "email_verified",
            // v2: "verified_email"; giá trị là bool JSON).
            options.ClaimActions.MapCustomJson(EmailVerifiedClaim, ReadEmailVerified);

            // Người dùng huỷ ở Google (access_denied), correlation/state hỏng, đổi code lỗi… → về trang đăng nhập.
            options.Events.OnRemoteFailure = context =>
            {
                var logger = context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(GoogleLogin));
                LogRemoteFailure(logger, context.Failure?.GetType().Name ?? "unknown", context.Failure?.Message ?? string.Empty);
                context.Response.Redirect(LoginErrorUrl(FailedError));
                context.HandleResponse();
                return Task.CompletedTask;
            };
        });

        return services;
    }

    /// <summary>
    /// Chống open redirect: chỉ nhận đường dẫn tương đối bắt đầu bằng một <c>/</c>. Từ chối <c>//host</c>, mọi
    /// <c>\</c> (trình duyệt coi <c>/\host</c> như <c>//host</c>), ký tự điều khiển/khoảng trắng (trình duyệt bỏ tab,
    /// xuống dòng: <c>/\t/host</c> thành <c>//host</c>) và ký tự ngoài ASCII (header Location phải là ASCII — FE phải
    /// encode). Sai → <c>/</c>.
    /// </summary>
    public static string SanitizeReturnUrl(string? returnUrl)
    {
        if (string.IsNullOrEmpty(returnUrl) || returnUrl.Length > _maxReturnUrlLength || returnUrl[0] != '/')
        {
            return "/";
        }

        if (returnUrl.Length > 1 && returnUrl[1] == '/')
        {
            return "/";
        }

        foreach (var c in returnUrl)
        {
            if (c is < '!' or > '~' or '\\')
            {
                return "/";
            }
        }

        return returnUrl;
    }

    public static string LoginErrorUrl(string code) => "/login?error=" + code;

    private static string? ReadEmailVerified(JsonElement user)
    {
        foreach (var key in new[] { "email_verified", "verified_email" })
        {
            if (user.TryGetProperty(key, out var value))
            {
                return value.ValueKind switch
                {
                    JsonValueKind.True => "true",
                    JsonValueKind.String when bool.TryParse(value.GetString(), out var parsed) && parsed => "true",
                    _ => "false",
                };
            }
        }

        return null;
    }

    // Không log token/code/state: chỉ loại lỗi và message của handler (vd. "Correlation failed.", "access_denied").
    [LoggerMessage(Level = LogLevel.Warning, Message = "Google login failed at callback: {FailureType} {FailureMessage}")]
    private static partial void LogRemoteFailure(ILogger logger, string failureType, string failureMessage);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Google login rejected: {Failure}")]
    public static partial void LogRejected(ILogger logger, string failure);

    [LoggerMessage(Level = LogLevel.Error, Message = "Google login could not be completed")]
    public static partial void LogCompletionError(ILogger logger, Exception exception);
}
