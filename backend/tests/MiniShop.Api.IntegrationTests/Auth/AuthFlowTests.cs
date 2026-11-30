using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using MiniShop.Api.IntegrationTests.Api;
using MiniShop.Infrastructure.Persistence;

namespace MiniShop.Api.IntegrationTests.Auth;

/// <summary>
/// F5/F6 qua HTTP thật: Register/LoginCommand đi qua ISender + pipeline (Logging → Validation) + Identity + PostgreSQL.
/// Mỗi test tự đăng ký email riêng nên không phụ thuộc thứ tự chạy.
/// </summary>
public sealed class AuthFlowTests(AuthApiFactory factory) : IClassFixture<AuthApiFactory>
{
    private const string _register = "/api/v1/auth/register";
    private const string _login = "/api/v1/auth/login";
    private const string _password = "Secret@123";
    private const string _cookieName = "ms_refresh";

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Register_then_login_returns_access_token_and_refresh_cookie_with_all_security_flags()
    {
        using var client = CreateClient();
        var email = NewEmail();

        using var registered = await factory.RegisterVerifiedAsync(client, new { fullName = "Nguyễn Văn A", email, password = _password }, _ct);
        registered.StatusCode.ShouldBe(HttpStatusCode.Created);
        var user = await ReadJsonAsync(registered);
        user.GetProperty("email").GetString().ShouldBe(email);
        user.GetProperty("fullName").GetString().ShouldBe("Nguyễn Văn A");
        Roles(user).ShouldBe(["Customer"]);

        var before = DateTimeOffset.UtcNow;
        using var login = await client.PostAsJsonAsync(_login, new { email, password = _password }, _ct);

        login.StatusCode.ShouldBe(HttpStatusCode.OK);
        login.Headers.CacheControl!.NoStore.ShouldBeTrue();
        var body = await ReadJsonAsync(login);
        body.GetProperty("accessToken").GetString().ShouldNotBeNullOrWhiteSpace();
        body.GetProperty("tokenType").GetString().ShouldBe("Bearer");
        body.GetProperty("expiresAt").GetDateTimeOffset().ShouldBe(before.AddMinutes(15), TimeSpan.FromMinutes(1));
        body.GetProperty("user").GetProperty("id").GetGuid().ShouldBe(user.GetProperty("id").GetGuid());
        Roles(body.GetProperty("user")).ShouldBe(["Customer"]);

        var setCookie = login.Headers.GetValues("Set-Cookie").ShouldHaveSingleItem();
        setCookie.ShouldStartWith(_cookieName + "=");
        var attributes = setCookie.Split(';', StringSplitOptions.TrimEntries).Skip(1)
            .Select(a => a.ToLowerInvariant()).ToArray();
        attributes.ShouldContain("httponly");
        attributes.ShouldContain("secure");
        attributes.ShouldContain("samesite=strict");
        attributes.ShouldContain("path=/api/v1/auth");
        attributes.ShouldContain(a => a.StartsWith("expires=", StringComparison.Ordinal));

        // Refresh token chỉ nằm trong cookie, không lộ ra body.
        var refreshToken = CookieValue(setCookie);
        (await login.Content.ReadAsStringAsync(_ct)).ShouldNotContain(refreshToken);
    }

    [Fact]
    public async Task Refresh_token_is_persisted_only_as_sha256_hash_never_in_raw_form()
    {
        using var client = CreateClient();
        var (userId, _, refreshToken) = await RegisterAndLoginAsync(client);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var rows = await db.RefreshTokens.AsNoTracking().Where(t => t.UserId == userId).ToListAsync(_ct);

        var row = rows.ShouldHaveSingleItem();
        row.TokenHash.ShouldBe(Sha256Hex(refreshToken));
        row.TokenHash.ShouldNotBe(refreshToken);
        row.ReplacedByHash.ShouldBeNull();
        row.RevokedAt.ShouldBeNull();
        row.FamilyId.ShouldNotBe(Guid.Empty);
        row.ExpiresAt.ShouldBe(row.CreatedAt.AddDays(7));
        refreshToken.Length.ShouldBeGreaterThanOrEqualTo(80); // 64 byte ngẫu nhiên → 86 ký tự Base64Url

        // Quét toàn bảng: không cột chuỗi nào chứa token gốc.
        var rawMatches = await db.Database
            .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM refresh_tokens WHERE token_hash = {refreshToken} OR replaced_by_hash = {refreshToken}")
            .SingleAsync(_ct);
        rawMatches.ShouldBe(0);
    }

    [Fact]
    public async Task Access_token_carries_only_sub_and_role_lives_15_minutes_and_is_accepted_by_jwt_bearer()
    {
        using var client = CreateClient();
        var (userId, accessToken, _) = await RegisterAndLoginAsync(client);

        var jwt = new JsonWebToken(accessToken);
        jwt.Subject.ShouldBe(userId.ToString());
        jwt.Claims.Where(c => c.Type == "role").Select(c => c.Value).ShouldBe(["Customer"]);
        (jwt.ValidTo - jwt.IssuedAt).ShouldBe(TimeSpan.FromMinutes(15));
        jwt.Issuer.ShouldBe("minishop-api");
        jwt.Audiences.ShouldBe(["minishop-web"]);
        jwt.Alg.ShouldBe("HS256");
        var claimTypes = jwt.Claims.Select(c => c.Type).ToHashSet();
        claimTypes.ShouldNotContain("email");
        claimTypes.ShouldBeSubsetOf(["sub", "role", "jti", "iss", "aud", "exp", "iat", "nbf"]);

        var me = await WhoAmIAsync(client, accessToken);
        me.UserId.ShouldBe(userId);
        me.IsCustomer.ShouldBeTrue();
        me.IsAdmin.ShouldBeFalse();
    }

    [Fact]
    public async Task Tampered_access_token_is_rejected_and_request_stays_anonymous()
    {
        using var client = CreateClient();
        var (_, accessToken, _) = await RegisterAndLoginAsync(client);
        var parts = accessToken.Split('.');
        var forgedPayload = Base64UrlJson(new { sub = Guid.NewGuid(), role = "Admin", iss = "minishop-api", aud = "minishop-web", exp = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds() });
        var forged = $"{parts[0]}.{forgedPayload}.{parts[2]}";

        var me = await WhoAmIAsync(client, forged);

        me.UserId.ShouldBeNull();
        me.IsAdmin.ShouldBeFalse();
    }

    [Fact]
    public async Task Seeded_admin_logs_in_with_admin_role()
    {
        using var client = CreateClient();

        using var login = await client.PostAsJsonAsync(_login, new { email = "admin@minishop.local", password = "Admin@123456" }, _ct);

        login.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await ReadJsonAsync(login);
        Roles(body.GetProperty("user")).ShouldBe(["Admin"]);
        (await WhoAmIAsync(client, body.GetProperty("accessToken").GetString()!)).IsAdmin.ShouldBeTrue();
    }

    [Fact]
    public async Task Register_with_existing_email_returns_400_with_error_on_email_field_only()
    {
        using var client = CreateClient();
        var email = NewEmail();
        using var first = await factory.RegisterVerifiedAsync(client, new { fullName = "A", email, password = _password }, _ct);
        first.StatusCode.ShouldBe(HttpStatusCode.Created);

        // Khác hoa/thường + khoảng trắng vẫn là cùng email.
        using var second = await factory.RegisterVerifiedAsync(client, new { fullName = "B", email = "  " + email.ToUpperInvariant(), password = _password }, _ct);

        var errors = await ReadValidationErrorsAsync(second);
        errors.EnumerateObject().Select(p => p.Name).ShouldBe(["email"]);
        Messages(errors, "email").ShouldBe(["Email đã được sử dụng."]);
    }

    [Fact]
    public async Task Register_with_invalid_payload_returns_400_with_errors_per_field_through_real_pipeline()
    {
        using var client = CreateClient();

        using var response = await factory.RegisterVerifiedAsync(client, new { fullName = " ", email = "not-an-email", password = "short" }, _ct);

        var errors = await ReadValidationErrorsAsync(response);
        errors.EnumerateObject().Select(p => p.Name).ShouldBe(["fullName", "email", "password"], ignoreOrder: true);
        Messages(errors, "fullName").ShouldBe(["Vui lòng nhập họ tên."]);
        Messages(errors, "email").ShouldBe(["Email không hợp lệ."]);
        // Policy mật khẩu đến từ Identity (thông báo tiếng Việt).
        Messages(errors, "password").ShouldContain("Mật khẩu tối thiểu 8 ký tự.");
        Messages(errors, "password").ShouldContain("Mật khẩu cần ít nhất một chữ số.");
        Messages(errors, "password").ShouldContain("Mật khẩu cần ít nhất một chữ hoa.");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Login_with_wrong_password_or_unknown_email_returns_same_401_and_no_cookie(bool knownEmail)
    {
        using var client = CreateClient();
        var email = NewEmail();
        if (knownEmail)
        {
            using var registered = await factory.RegisterVerifiedAsync(client, new { fullName = "A", email, password = _password }, _ct);
            registered.StatusCode.ShouldBe(HttpStatusCode.Created);
        }

        using var response = await client.PostAsJsonAsync(_login, new { email, password = "Wrong@1234" }, _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        response.Headers.Contains("Set-Cookie").ShouldBeFalse();
        var problem = await ReadJsonAsync(response);
        problem.GetProperty("title").GetString().ShouldBe("Email hoặc mật khẩu không đúng");
        problem.GetProperty("code").GetString().ShouldBe("auth.invalid_credentials");
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account_so_even_the_right_password_is_rejected()
    {
        using var client = CreateClient();
        var email = NewEmail();
        using var registered = await factory.RegisterVerifiedAsync(client, new { fullName = "A", email, password = _password }, _ct);
        registered.StatusCode.ShouldBe(HttpStatusCode.Created);

        for (var i = 0; i < 5; i++)
        {
            using var wrong = await client.PostAsJsonAsync(_login, new { email, password = "Wrong@1234" }, _ct);
            wrong.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        using var right = await client.PostAsJsonAsync(_login, new { email, password = _password }, _ct);
        right.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private HttpClient CreateClient() =>
        // Không để HttpClient nuốt Set-Cookie: test đọc trực tiếp header.
        factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { HandleCookies = false });

    private async Task<(Guid UserId, string AccessToken, string RefreshToken)> RegisterAndLoginAsync(HttpClient client)
    {
        var email = NewEmail();
        using var registered = await factory.RegisterVerifiedAsync(client, new { fullName = "Khách Test", email, password = _password }, _ct);
        registered.StatusCode.ShouldBe(HttpStatusCode.Created);
        using var login = await client.PostAsJsonAsync(_login, new { email, password = _password }, _ct);
        login.StatusCode.ShouldBe(HttpStatusCode.OK);

        var body = await ReadJsonAsync(login);
        return (body.GetProperty("user").GetProperty("id").GetGuid(),
                body.GetProperty("accessToken").GetString()!,
                CookieValue(login.Headers.GetValues("Set-Cookie").Single()));
    }

    private async Task<WhoAmIResponse> WhoAmIAsync(HttpClient client, string accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ProbeEndpoints.WhoAmI);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await client.SendAsync(request, _ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<WhoAmIResponse>(_ct))!;
    }

    private async Task<JsonElement> ReadValidationErrorsAsync(HttpResponseMessage response)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        var problem = await ReadJsonAsync(response);
        problem.GetProperty("title").GetString().ShouldBe("Dữ liệu không hợp lệ");
        return problem.GetProperty("errors");
    }

    private async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(_ct);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: _ct);
        return document.RootElement.Clone();
    }

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@example.com";

    private static string CookieValue(string setCookie) =>
        setCookie.Split(';')[0][(_cookieName.Length + 1)..];

    private static string Sha256Hex(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static string Base64UrlJson(object value) =>
        System.Buffers.Text.Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(value));

    private static string?[] Roles(JsonElement user) =>
        [.. user.GetProperty("roles").EnumerateArray().Select(r => r.GetString())];

    private static string?[] Messages(JsonElement errors, string field) =>
        [.. errors.GetProperty(field).EnumerateArray().Select(e => e.GetString())];
}
