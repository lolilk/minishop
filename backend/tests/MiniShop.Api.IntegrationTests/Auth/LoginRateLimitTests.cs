using System.Net;
using System.Net.Http.Json;
using MiniShop.Api.IntegrationTests.Api;

namespace MiniShop.Api.IntegrationTests.Auth;

/// <summary>
/// Rate limiter của login với cấu hình mặc định (5 lần/60 giây/IP). Host riêng (class fixture) nên bộ đếm không bị
/// test khác dùng chung. Body rỗng → 400 ở validator, không cần DB; lần thứ 6 bị chặn trước cả khi vào handler.
/// </summary>
public sealed class LoginRateLimitTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Sixth_login_attempt_within_a_minute_returns_429_problem_with_retry_after()
    {
        using var client = factory.CreateClient();

        for (var i = 0; i < 5; i++)
        {
            using var allowed = await client.PostAsJsonAsync("/api/v1/auth/login", new { email = "", password = "" }, _ct);
            allowed.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        using var limited = await client.PostAsJsonAsync("/api/v1/auth/login", new { email = "", password = "" }, _ct);

        limited.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        limited.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        int.Parse(limited.Headers.GetValues("Retry-After").Single(), System.Globalization.CultureInfo.InvariantCulture)
            .ShouldBeInRange(1, 60);
        var problem = await limited.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(_ct);
        problem.GetProperty("status").GetInt32().ShouldBe(429);
        problem.GetProperty("title").GetString().ShouldBe("Quá nhiều yêu cầu, vui lòng thử lại sau");

        // Chỉ login bị giới hạn: register vẫn xử lý bình thường (400 vì dữ liệu sai, không phải 429).
        for (var i = 0; i < 6; i++)
        {
            using var register = await client.PostAsJsonAsync("/api/v1/auth/register", new { fullName = "", email = "x", password = "" }, _ct);
            register.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }
    }
}
