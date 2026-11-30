using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Options;
using MiniShop.Api.IntegrationTests.Api;

namespace MiniShop.Api.IntegrationTests.Security;

/// <summary>Host thật với <c>Cors:AllowedOrigins</c> = một origin SPA (thay giá trị dev).</summary>
public sealed class CorsApiFactory : ApiFactory
{
    public const string AllowedOrigin = "https://shop.test";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Cors:AllowedOrigins:0", AllowedOrigin);
    }
}

/// <summary>CORS chỉ cho origin của SPA trong cấu hình, kèm credentials; không bao giờ wildcard.</summary>
public sealed class CorsTests(CorsApiFactory factory) : IClassFixture<CorsApiFactory>
{
    private const string _evilOrigin = "https://evil.test";

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/api/v1/auth/refresh", "POST")]
    [InlineData("/api/v1/auth/login", "POST")]
    [InlineData("/api/v1/admin/ping", "GET")]
    public async Task Preflight_from_allowed_origin_returns_allow_origin_and_allow_credentials(string path, string method)
    {
        using var client = factory.CreateClient();

        using var response = await PreflightAsync(client, path, method, CorsApiFactory.AllowedOrigin);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Header(response, "Access-Control-Allow-Origin").ShouldBe(CorsApiFactory.AllowedOrigin);
        Header(response, "Access-Control-Allow-Credentials").ShouldBe("true");
        Header(response, "Access-Control-Allow-Methods")!.ShouldContain(method);
        Header(response, "Access-Control-Allow-Headers")!.ToLowerInvariant().ShouldContain("authorization");
    }

    [Theory]
    [InlineData(_evilOrigin)]
    [InlineData("http://shop.test")]          // khác scheme
    [InlineData("https://shop.test:8443")]    // khác port
    [InlineData("https://sub.shop.test")]     // subdomain
    [InlineData("null")]                      // iframe sandbox / file://
    public async Task Preflight_from_other_origin_gets_no_cors_headers(string origin)
    {
        using var client = factory.CreateClient();

        using var response = await PreflightAsync(client, "/api/v1/auth/refresh", "POST", origin);

        response.Headers.Contains("Access-Control-Allow-Origin").ShouldBeFalse();
        response.Headers.Contains("Access-Control-Allow-Credentials").ShouldBeFalse();
    }

    [Fact]
    public async Task Actual_request_from_allowed_origin_exposes_cors_headers_even_on_401()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/admin/ping");
        request.Headers.Add("Origin", CorsApiFactory.AllowedOrigin);

        using var response = await client.SendAsync(request, _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        Header(response, "Access-Control-Allow-Origin").ShouldBe(CorsApiFactory.AllowedOrigin);
        Header(response, "Access-Control-Allow-Credentials").ShouldBe("true");
        Header(response, "Access-Control-Expose-Headers")!.ShouldContain("X-Correlation-Id");
    }

    [Fact]
    public async Task Actual_request_from_other_origin_gets_no_cors_headers()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/admin/ping");
        request.Headers.Add("Origin", _evilOrigin);

        using var response = await client.SendAsync(request, _ct);

        response.Headers.Contains("Access-Control-Allow-Origin").ShouldBeFalse();
        response.Headers.Contains("Access-Control-Allow-Credentials").ShouldBeFalse();
    }

    [Theory]
    [InlineData("*")]
    [InlineData("https://*.shop.test")]
    [InlineData("https://shop.test/app")]
    [InlineData("shop.test")]
    [InlineData("ftp://shop.test")]
    public async Task App_refuses_to_start_with_wildcard_or_malformed_origin(string origin)
    {
        await using var app = StandaloneApp.Build(new Dictionary<string, string?> { ["Cors:AllowedOrigins:0"] = origin });

        var exception = await Should.ThrowAsync<OptionsValidationException>(() => app.StartAsync(_ct));

        exception.Message.ShouldContain("Cors:AllowedOrigins");
    }

    private async Task<HttpResponseMessage> PreflightAsync(HttpClient client, string path, string method, string origin)
    {
        using var request = new HttpRequestMessage(HttpMethod.Options, path);
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", method);
        request.Headers.Add("Access-Control-Request-Headers", "authorization,content-type");
        return await client.SendAsync(request, _ct);
    }

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : null;
}

/// <summary>
/// Kiểm Origin cho endpoint dựa vào cookie (<c>/auth/refresh</c>, <c>/auth/logout</c>): Origin lạ → 403
/// <c>auth.untrusted_origin</c>; origin SPA, cùng origin, hoặc không có Origin → đi tiếp tới handler.
/// Luồng có cookie thật (token không bị xoay/thu hồi khi bị chặn) ở <c>RefreshLogoutTests</c>.
/// </summary>
public sealed class TrustedOriginTests(CorsApiFactory factory) : IClassFixture<CorsApiFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/api/v1/auth/refresh", "https://evil.test")]
    [InlineData("/api/v1/auth/refresh", "null")]
    [InlineData("/api/v1/auth/refresh", "http://shop.test")]
    [InlineData("/api/v1/auth/logout", "https://evil.test")]
    public async Task Untrusted_origin_gets_403_problem(string path, string origin)
    {
        using var client = factory.CreateClient();

        using var response = await PostAsync(client, path, origin);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(_ct)).RootElement;
        problem.GetProperty("code").GetString().ShouldBe("auth.untrusted_origin");
        problem.GetProperty("status").GetInt32().ShouldBe(403);
        problem.TryGetProperty("traceId", out _).ShouldBeTrue();
        response.Headers.Contains("Set-Cookie").ShouldBeFalse(); // logout bị chặn thì cũng không xoá cookie
    }

    [Theory]
    [InlineData(null, null)]                                       // không phải trình duyệt
    [InlineData(CorsApiFactory.AllowedOrigin, null)]               // SPA dev/khác origin trong danh sách
    [InlineData("http://localhost", null)]                         // cùng host với API (TestServer: localhost)
    [InlineData("https://shop.example", "same-origin")]            // sau proxy: Host khác nhưng trình duyệt nói cùng origin
    public async Task Trusted_or_missing_origin_reaches_the_handler(string? origin, string? secFetchSite)
    {
        using var client = factory.CreateClient();

        using var refresh = await PostAsync(client, "/api/v1/auth/refresh", origin, secFetchSite);
        using var logout = await PostAsync(client, "/api/v1/auth/logout", origin, secFetchSite);

        refresh.StatusCode.ShouldBe(HttpStatusCode.Unauthorized); // không có cookie → handler trả 401
        logout.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Cross_site_fetch_metadata_does_not_bypass_the_check()
    {
        using var client = factory.CreateClient();

        using var response = await PostAsync(client, "/api/v1/auth/refresh", "https://evil.test", "cross-site");

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    private async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, string? origin, string? secFetchSite = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        if (secFetchSite is not null)
        {
            request.Headers.Add("Sec-Fetch-Site", secFetchSite);
        }

        return await client.SendAsync(request, _ct);
    }
}
