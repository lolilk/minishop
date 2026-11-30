using System.Net;
using System.Net.Http.Json;
using MiniShop.Api.IntegrationTests.Api;

namespace MiniShop.Api.IntegrationTests.Auth;

/// <summary>
/// Rate limiter của register với cấu hình mặc định (10 lần/10 phút/IP) — register báo "email đã tồn tại" nên phải
/// chặn dò email hàng loạt (OWASP A07). Host riêng (class fixture) nên bộ đếm không dùng chung với test khác. Body sai
/// → 400 ở validator, không cần DB; lần thứ 11 bị chặn trước khi vào handler.
/// </summary>
public sealed class RegisterRateLimitTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string _register = "/api/v1/auth/register";

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Eleventh_register_attempt_within_ten_minutes_returns_429_problem_with_retry_after()
    {
        using var client = factory.CreateClient();
        var body = new { fullName = "", email = "x", password = "" };

        for (var i = 0; i < 10; i++)
        {
            using var allowed = await client.PostAsJsonAsync(_register, body, _ct);
            allowed.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        using var limited = await client.PostAsJsonAsync(_register, body, _ct);

        limited.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        limited.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        int.Parse(limited.Headers.GetValues("Retry-After").Single(), System.Globalization.CultureInfo.InvariantCulture)
            .ShouldBeInRange(1, 600);
        var problem = await limited.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(_ct);
        problem.GetProperty("status").GetInt32().ShouldBe(429);
        problem.GetProperty("title").GetString().ShouldBe("Quá nhiều yêu cầu, vui lòng thử lại sau");

        // Policy register tách khỏi login: login vẫn tới validator (400), không bị 429 vì register.
        using var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email = "", password = "" }, _ct);
        login.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }
}
