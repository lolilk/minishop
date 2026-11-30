using System.Net;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using MiniShop.Api.IntegrationTests.Api;
using MiniShop.Api.Security;

namespace MiniShop.Api.IntegrationTests.Auth;

/// <summary>
/// N11 khi KHÔNG có <c>Authentication:Google:ClientId/ClientSecret</c> (mặc định của repo và CI): app vẫn khởi động,
/// scheme Google không tồn tại, link đăng nhập Google đưa người dùng về trang đăng nhập kèm <c>google_failed</c>.
/// </summary>
public sealed class GoogleLoginWithoutConfigurationTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Google_scheme_is_not_registered_and_start_redirects_to_login_with_google_failed()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync("/api/v1/auth/google?returnUrl=/orders", _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().ShouldBe("/login?error=" + GoogleLogin.FailedError);
        var schemes = factory.Services.GetRequiredService<IAuthenticationSchemeProvider>();
        (await schemes.GetSchemeAsync(GoogleLogin.Scheme)).ShouldBeNull();
        // JWT vẫn là scheme mặc định: cookie tạm của Google không đổi cách API xác thực request.
        (await schemes.GetDefaultAuthenticateSchemeAsync()).ShouldNotBeNull().Name.ShouldBe("Bearer");
    }

    [Fact]
    public async Task Google_redirect_endpoints_stay_out_of_the_openapi_document()
    {
        // Điều hướng trình duyệt (302), không phải API JSON: orval không sinh hook, snapshot frontend/openapi/v1.json không đổi.
        using var client = factory.CreateClient();

        var json = await client.GetStringAsync("/openapi/v1.json", _ct);

        json.ShouldNotContain("/api/v1/auth/google");
    }
}

/// <summary>
/// Rate limiter <c>external-login</c> với cấu hình mặc định. Host riêng (class fixture riêng) nên bộ đếm không bị
/// test khác dùng chung; Google không cấu hình nên mỗi lần được phép là một 302 về <c>/login</c>.
/// </summary>
public sealed class GoogleLoginRateLimitTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Eleventh_start_within_a_minute_returns_429_problem_with_retry_after()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        for (var i = 0; i < 10; i++) // RateLimiting:ExternalLogin mặc định 10 lần / 60 giây / IP
        {
            using var allowed = await client.GetAsync("/api/v1/auth/google", _ct);
            allowed.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        }

        using var limited = await client.GetAsync("/api/v1/auth/google", _ct);

        limited.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        limited.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        limited.Headers.Contains("Retry-After").ShouldBeTrue();
    }
}

/// <summary>Bộ lọc <c>returnUrl</c> chống open redirect (N11).</summary>
public sealed class GoogleReturnUrlTests
{
    [Theory]
    [InlineData("/", "/")]
    [InlineData("/orders", "/orders")]
    [InlineData("/products/1?tab=info#top", "/products/1?tab=info#top")]
    [InlineData("/san-pham%20moi", "/san-pham%20moi")]
    [InlineData(null, "/")]
    [InlineData("", "/")]
    [InlineData("orders", "/")]
    [InlineData("//evil.example", "/")]
    [InlineData("///evil.example", "/")]
    [InlineData("/\\evil.example", "/")]
    [InlineData("/orders\\..\\x", "/")]
    [InlineData("https://evil.example", "/")]
    [InlineData("javascript:alert(1)", "/")]
    [InlineData("/\t/evil.example", "/")]
    [InlineData("/orders\r\nSet-Cookie: x=1", "/")]
    [InlineData("/sản-phẩm", "/")]
    public void Only_local_absolute_paths_are_kept(string? returnUrl, string expected) =>
        GoogleLogin.SanitizeReturnUrl(returnUrl).ShouldBe(expected);

    [Fact]
    public void Overlong_return_url_is_replaced_by_root() =>
        GoogleLogin.SanitizeReturnUrl("/" + new string('a', 2048)).ShouldBe("/");
}
