using System.Security.Claims;
using Mediator;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.HttpResults;
using MiniShop.Api.Security;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Features.Auth;
using MiniShop.Application.Features.Auth.Commands;

namespace MiniShop.Api.Endpoints;

internal static class AuthEndpoints
{
    /// <summary>
    /// <c>/api/v1/auth</c>: đăng ký (F5; mặc định tạo tài khoản ngay, bước OTP qua email chỉ khi bật
    /// <c>Registration:RequireEmailVerification</c>), đăng nhập (F6), làm mới phiên, đăng xuất (F7). Cả group là anonymous:
    /// refresh/logout xác định phiên bằng cookie refresh token, không cần access token còn hạn. Vì dựa vào cookie,
    /// refresh/logout có thêm <see cref="TrustedOriginFilter"/> (Origin lạ → 403) chống CSRF. Đăng nhập Google (N11) là
    /// điều hướng của trình duyệt (302), không phải API JSON → không đưa vào OpenAPI (orval không sinh hook vô nghĩa).
    /// </summary>
    public static RouteGroupBuilder MapAuthEndpoints(this RouteGroupBuilder api)
    {
        var auth = api.MapGroup("/auth").WithTags("Auth").AllowAnonymous();

        auth.MapPost("/register", RegisterAsync)
            .WithName("Register")
            .WithSummary("Đăng ký tài khoản khách: 201 khi tạo ngay; 202 khi bật xác thực email (đã gửi mã OTP, chưa tạo tài khoản)")
            .RequireRateLimiting(RateLimiting.RegisterPolicy)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        auth.MapPost("/register/verify", VerifyRegistrationAsync)
            .WithName("VerifyRegistration")
            .WithSummary("Đăng ký bước 2: nhập đúng mã OTP thì tạo tài khoản khách (role Customer)")
            .RequireRateLimiting(RateLimiting.VerifyRegistrationPolicy)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        // Chung bucket với /register: cả hai đều gửi email, cùng một giới hạn chống spam hộp thư theo IP.
        auth.MapPost("/register/resend", ResendRegistrationCodeAsync)
            .WithName("ResendRegistrationCode")
            .WithSummary("Gửi lại mã OTP cho đăng ký đang chờ (sau thời gian chờ)")
            .RequireRateLimiting(RateLimiting.RegisterPolicy)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        auth.MapPost("/login", LoginAsync)
            .WithName("Login")
            .WithSummary("Đăng nhập: access token trong body, refresh token trong cookie HttpOnly")
            .RequireRateLimiting(RateLimiting.LoginPolicy)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        auth.MapPost("/refresh", RefreshAsync)
            .WithName("Refresh")
            .WithSummary("Làm mới phiên bằng cookie refresh token: xoay vòng refresh token, phát access token mới")
            .AddEndpointFilter<TrustedOriginFilter>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        auth.MapPost("/logout", LogoutAsync)
            .WithName("Logout")
            .WithSummary("Đăng xuất: thu hồi refresh token của phiên và xoá cookie (idempotent)")
            .AddEndpointFilter<TrustedOriginFilter>()
            .ProducesProblem(StatusCodes.Status403Forbidden);

        auth.MapGet("/google", StartGoogleLoginAsync)
            .WithName("GoogleLogin")
            .RequireRateLimiting(RateLimiting.ExternalLoginPolicy)
            .ExcludeFromDescription();

        // Google KHÔNG gọi thẳng endpoint này: callback (/google/callback) do middleware xác thực xử lý, xong mới 302 tới đây.
        auth.MapGet("/google/complete", CompleteGoogleLoginAsync)
            .WithName("GoogleLoginComplete")
            .ExcludeFromDescription();

        return api;
    }

    /// <summary>
    /// Bắt đầu đăng nhập Google: 302 sang Google. <c>returnUrl</c> đã lọc (chỉ đường dẫn nội bộ) được giữ trong
    /// <c>state</c> (mã hoá bằng Data Protection) nên không sửa được trên đường đi. Google chưa cấu hình → về trang đăng
    /// nhập kèm lỗi (người dùng bấm một link, trả JSON 404 sẽ là trang trắng khó hiểu).
    /// </summary>
    private static async Task<Results<ChallengeHttpResult, RedirectHttpResult>> StartGoogleLoginAsync(
        string? returnUrl, IAuthenticationSchemeProvider schemes)
    {
        if (await schemes.GetSchemeAsync(GoogleLogin.Scheme) is null)
        {
            return TypedResults.Redirect(GoogleLogin.LoginErrorUrl(GoogleLogin.FailedError));
        }

        var properties = new AuthenticationProperties { RedirectUri = GoogleLogin.CompletePath };
        properties.Items[GoogleLogin.ReturnUrlItem] = GoogleLogin.SanitizeReturnUrl(returnUrl);
        return TypedResults.Challenge(properties, [GoogleLogin.Scheme]);
    }

    /// <summary>
    /// Hoàn tất: đọc rồi xoá cookie tạm, áp quy tắc N11 (<see cref="ExternalLoginCommand"/>), đặt cookie refresh (family
    /// mới, giống login thường) và 302 về <c>returnUrl</c>. Mọi thất bại → 302 <c>/login?error=…</c>.
    /// </summary>
    private static async Task<RedirectHttpResult> CompleteGoogleLoginAsync(
        HttpContext http, ISender sender, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        var external = await http.AuthenticateAsync(GoogleLogin.ExternalCookieScheme);
        await http.SignOutAsync(GoogleLogin.ExternalCookieScheme); // cookie tạm chỉ dùng một lần
        if (!external.Succeeded)
        {
            return TypedResults.Redirect(GoogleLogin.LoginErrorUrl(GoogleLogin.FailedError));
        }

        var principal = external.Principal;
        var providerKey = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(providerKey))
        {
            return TypedResults.Redirect(GoogleLogin.LoginErrorUrl(GoogleLogin.FailedError));
        }

        var command = new ExternalLoginCommand(
            GoogleLogin.Scheme,
            providerKey,
            principal.FindFirstValue(ClaimTypes.Email),
            principal.FindFirstValue(GoogleLogin.EmailVerifiedClaim) == "true",
            principal.FindFirstValue(ClaimTypes.Name));

        var logger = loggers.CreateLogger(typeof(GoogleLogin));
        ExternalLoginResult result;
        try
        {
            result = await sender.Send(command, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Điều hướng của trình duyệt: lỗi hạ tầng vẫn đưa người dùng về trang đăng nhập (google_failed) thay vì
            // một trang JSON 500. Chi tiết chỉ nằm trong log (có correlation id).
            GoogleLogin.LogCompletionError(logger, ex);
            return TypedResults.Redirect(GoogleLogin.LoginErrorUrl(GoogleLogin.FailedError));
        }

        if (result is not { User: not null, RefreshToken: { } refreshToken })
        {
            GoogleLogin.LogRejected(logger, result.Failure?.ToString() ?? nameof(ExternalLoginFailure.Failed));
            return TypedResults.Redirect(GoogleLogin.LoginErrorUrl(result.Failure switch
            {
                ExternalLoginFailure.NotAllowed => GoogleLogin.NotAllowedError,
                ExternalLoginFailure.LockedOut => GoogleLogin.LockedOutError,
                _ => GoogleLogin.FailedError,
            }));
        }

        RefreshTokenCookie.Append(http.Response, refreshToken.Token, refreshToken.ExpiresAt);
        var properties = external.Properties;
        var returnUrl = properties?.Items.TryGetValue(GoogleLogin.ReturnUrlItem, out var value) == true ? value : null;
        return TypedResults.Redirect(GoogleLogin.SanitizeReturnUrl(returnUrl));
    }

    /// <summary>
    /// 201 + người dùng: tài khoản đã tạo (mặc định). 202: bật xác thực email — mã đã gửi, tài khoản CHƯA tồn tại, chỉ có
    /// sau bước verify. Cả hai trường hợp đều không phát token: FE chuyển sang màn đăng nhập.
    /// </summary>
    private static async Task<Results<Created<AuthUserResponse>, Accepted<RegistrationPendingResponse>>> RegisterAsync(
        RegisterRequest request, ISender sender, CancellationToken cancellationToken)
    {
        var outcome = await sender.Send(new RegisterCommand(request.FullName, request.Email, request.Password), cancellationToken);
        return outcome switch
        {
            { User: { } user } => TypedResults.Created((string?)null, ToResponse(user)),
            { Pending: { } pending } => TypedResults.Accepted((string?)null, ToResponse(pending)),
            _ => throw new InvalidOperationException("RegisterOutcome không có User lẫn Pending."),
        };
    }

    private static async Task<Created<AuthUserResponse>> VerifyRegistrationAsync(
        VerifyRegistrationRequest request, ISender sender, CancellationToken cancellationToken)
    {
        var user = await sender.Send(new VerifyRegistrationCommand(request.Email, request.Otp), cancellationToken);
        // Không có Location: chưa có endpoint "hồ sơ" để trỏ tới (ngoại lệ ghi ở skill aspnetcore-api-security §3.1);
        // FE xác thực xong thì gọi /auth/login.
        return TypedResults.Created((string?)null, ToResponse(user));
    }

    private static async Task<Accepted<RegistrationPendingResponse>> ResendRegistrationCodeAsync(
        ResendRegistrationCodeRequest request, ISender sender, CancellationToken cancellationToken)
    {
        var pending = await sender.Send(new ResendRegistrationCodeCommand(request.Email), cancellationToken);
        return TypedResults.Accepted((string?)null, ToResponse(pending));
    }

    private static RegistrationPendingResponse ToResponse(RegistrationPending pending) =>
        new(pending.Email, pending.ExpiresAt, pending.ResendAvailableAt);

    private static async Task<Ok<AuthTokenResponse>> LoginAsync(
        LoginRequest request, ISender sender, HttpResponse response, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new LoginCommand(request.Email, request.Password), cancellationToken);
        return IssueSession(response, result.User, result.AccessToken, result.RefreshToken);
    }

    private static async Task<Ok<AuthTokenResponse>> RefreshAsync(
        HttpRequest request, HttpResponse response, ISender sender, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new RefreshTokenCommand(RefreshTokenCookie.Read(request)), cancellationToken);
        return IssueSession(response, result.User, result.AccessToken, result.RefreshToken);
    }

    private static async Task<NoContent> LogoutAsync(
        HttpRequest request, HttpResponse response, ISender sender, CancellationToken cancellationToken)
    {
        await sender.Send(new LogoutCommand(RefreshTokenCookie.Read(request)), cancellationToken);
        RefreshTokenCookie.Delete(response);
        return TypedResults.NoContent();
    }

    /// <summary>Refresh token vào cookie HttpOnly, access token vào body (không cache vì body chứa token).</summary>
    private static Ok<AuthTokenResponse> IssueSession(
        HttpResponse response, AuthenticatedUser user, AccessToken accessToken, IssuedRefreshToken refreshToken)
    {
        RefreshTokenCookie.Append(response, refreshToken.Token, refreshToken.ExpiresAt);
        response.Headers.CacheControl = "no-store";

        return TypedResults.Ok(new AuthTokenResponse(accessToken.Token, "Bearer", accessToken.ExpiresAt, ToResponse(user)));
    }

    private static AuthUserResponse ToResponse(AuthenticatedUser user) =>
        new(user.Id, user.Email, user.FullName, user.Roles);
}
