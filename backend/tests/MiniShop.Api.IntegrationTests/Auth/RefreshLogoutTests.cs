using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using MiniShop.Infrastructure.Identity;
using MiniShop.Infrastructure.Persistence;

namespace MiniShop.Api.IntegrationTests.Auth;

/// <summary>
/// F7 + N3 qua HTTP thật trên PostgreSQL: refresh xoay vòng (token cũ bị thu hồi, token mới cùng family), dùng lại
/// token đã thu hồi → thu hồi cả family, đăng xuất thu hồi và xoá cookie, token hết hạn/user đã bị xoá → 401;
/// lockout do đăng nhập sai không cắt phiên đang chạy.
/// </summary>
public sealed class RefreshLogoutTests(AuthApiFactory factory) : IClassFixture<AuthApiFactory>
{
    private const string _register = "/api/v1/auth/register";
    private const string _login = "/api/v1/auth/login";
    private const string _refresh = "/api/v1/auth/refresh";
    private const string _logout = "/api/v1/auth/logout";
    private const string _password = "Secret@123";
    private const string _cookieName = "ms_refresh";
    private const string _invalidRefreshCode = "auth.invalid_refresh_token";

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Valid_refresh_returns_new_access_token_and_rotated_cookie_with_all_security_flags()
    {
        using var client = CreateClient();
        var session = await RegisterAndLoginAsync(client);

        var before = DateTimeOffset.UtcNow;
        using var response = await RefreshAsync(client, session.RefreshToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
        var body = await ReadJsonAsync(response);
        body.GetProperty("tokenType").GetString().ShouldBe("Bearer");
        body.GetProperty("expiresAt").GetDateTimeOffset().ShouldBe(before.AddMinutes(15), TimeSpan.FromMinutes(1));
        body.GetProperty("user").GetProperty("id").GetGuid().ShouldBe(session.UserId);
        Roles(body.GetProperty("user")).ShouldBe(["Customer"]);
        var accessToken = body.GetProperty("accessToken").GetString()!;
        new JsonWebToken(accessToken).Subject.ShouldBe(session.UserId.ToString());

        var setCookie = response.Headers.GetValues("Set-Cookie").ShouldHaveSingleItem();
        setCookie.ShouldStartWith(_cookieName + "=");
        var attributes = Attributes(setCookie);
        attributes.ShouldContain("httponly");
        attributes.ShouldContain("secure");
        attributes.ShouldContain("samesite=strict");
        attributes.ShouldContain("path=/api/v1/auth");
        attributes.ShouldContain(a => a.StartsWith("expires=", StringComparison.Ordinal));

        var newToken = CookieValue(setCookie);
        newToken.ShouldNotBe(session.RefreshToken);
        (await response.Content.ReadAsStringAsync(_ct)).ShouldNotContain(newToken);

        // DB: token cũ bị thu hồi và trỏ tới hash token mới; token mới cùng family, còn hiệu lực.
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var rows = await db.RefreshTokens.AsNoTracking().Where(t => t.UserId == session.UserId).ToListAsync(_ct);
        rows.Count.ShouldBe(2);
        var old = rows.Single(t => t.TokenHash == Sha256Hex(session.RefreshToken));
        var rotated = rows.Single(t => t.TokenHash == Sha256Hex(newToken));
        old.RevokedAt.ShouldNotBeNull();
        old.ReplacedByHash.ShouldBe(rotated.TokenHash);
        rotated.FamilyId.ShouldBe(old.FamilyId);
        rotated.RevokedAt.ShouldBeNull();
        rotated.ReplacedByHash.ShouldBeNull();

        // Token mới dùng tiếp được (chuỗi xoay vòng).
        using var next = await RefreshAsync(client, newToken);
        next.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Reusing_a_refresh_token_returns_401_and_revokes_the_whole_family_including_the_rotated_token()
    {
        using var client = CreateClient();
        var session = await RegisterAndLoginAsync(client);

        using var first = await RefreshAsync(client, session.RefreshToken);
        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        var rotatedToken = CookieValue(first.Headers.GetValues("Set-Cookie").Single());

        using var second = await RefreshAsync(client, session.RefreshToken);
        await ShouldBeInvalidRefreshAsync(second);

        // Reuse detection: token hợp lệ sinh ra từ lần 1 cũng bị thu hồi (kẻ đánh cắp lẫn chủ đều phải đăng nhập lại).
        using var afterReuse = await RefreshAsync(client, rotatedToken);
        await ShouldBeInvalidRefreshAsync(afterReuse);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var rows = await db.RefreshTokens.AsNoTracking().Where(t => t.UserId == session.UserId).ToListAsync(_ct);
        rows.Count.ShouldBe(2); // lần dùng lại không phát thêm token
        rows.ShouldAllBe(t => t.RevokedAt != null);
    }

    [Fact]
    public async Task Parallel_refreshes_with_the_same_token_let_exactly_one_succeed()
    {
        using var client = CreateClient();
        var session = await RegisterAndLoginAsync(client);

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 5).Select(_ => RefreshAsync(client, session.RefreshToken)));
        try
        {
            responses.Count(r => r.StatusCode == HttpStatusCode.OK).ShouldBe(1);
            responses.Count(r => r.StatusCode == HttpStatusCode.Unauthorized).ShouldBe(4);
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }

        // Chỉ đúng một token mới được phát (không có hai nhánh song song trong cùng family).
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var rows = await db.RefreshTokens.AsNoTracking().Where(t => t.UserId == session.UserId).ToListAsync(_ct);
        rows.Count.ShouldBe(2);
        rows.Select(t => t.FamilyId).Distinct().ShouldHaveSingleItem();
    }

    /// <summary>
    /// Cuộc đua được dựng chắc chắn (không phụ thuộc may rủi lịch chạy): một transaction bên ngoài đóng vai request
    /// "thắng" — đã thu hồi token nhưng CHƯA commit. Request refresh đọc thấy token còn hiệu lực, rồi bị chặn ở khoá
    /// dòng của câu UPDATE. Sau khi bên ngoài commit, UPDATE phải đánh giá lại <c>revoked_at IS NULL</c> → 0 dòng →
    /// 401 và thu hồi family. Bỏ điều kiện đó (đột biến) thì request này cũng nhận token mới → test đỏ.
    /// </summary>
    [Fact]
    public async Task Refresh_that_loses_the_race_on_the_row_lock_returns_401_and_revokes_the_family()
    {
        using var client = CreateClient();
        var session = await RegisterAndLoginAsync(client);
        var hash = Sha256Hex(session.RefreshToken);

        await using var winnerScope = factory.Services.CreateAsyncScope();
        var winner = winnerScope.ServiceProvider.GetRequiredService<AppDbContext>();
        await using var transaction = await winner.Database.BeginTransactionAsync(_ct);
        await winner.RefreshTokens.Where(t => t.TokenHash == hash)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, DateTimeOffset.UtcNow), _ct);

        var loser = RefreshAsync(client, session.RefreshToken);
        await WaitForBlockedLockAsync(loser);
        await transaction.CommitAsync(_ct);

        using var response = await loser;
        await ShouldBeInvalidRefreshAsync(response);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.RefreshTokens.AsNoTracking().Where(t => t.UserId == session.UserId).ToListAsync(_ct))
            .ShouldHaveSingleItem().ReplacedByHash.ShouldBeNull(); // không phát token mới
    }

    [Fact]
    public async Task Logout_revokes_the_refresh_token_and_deletes_the_cookie_so_refresh_returns_401()
    {
        using var client = CreateClient();
        var session = await RegisterAndLoginAsync(client);

        using var logout = await PostWithCookieAsync(client, _logout, session.RefreshToken);

        logout.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        ShouldDeleteCookie(logout);

        using var refresh = await RefreshAsync(client, session.RefreshToken);
        await ShouldBeInvalidRefreshAsync(refresh);
    }

    [Fact]
    public async Task Logout_after_rotation_revokes_the_current_token_of_that_session()
    {
        using var client = CreateClient();
        var session = await RegisterAndLoginAsync(client);
        using var rotated = await RefreshAsync(client, session.RefreshToken);
        var current = CookieValue(rotated.Headers.GetValues("Set-Cookie").Single());

        using var logout = await PostWithCookieAsync(client, _logout, current);
        logout.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        using var refresh = await RefreshAsync(client, current);
        await ShouldBeInvalidRefreshAsync(refresh);
    }

    [Fact]
    public async Task Logout_only_ends_its_own_session_other_logins_keep_working()
    {
        using var client = CreateClient();
        var email = NewEmail();
        var first = await RegisterAndLoginAsync(client, email);
        var second = await LoginAsync(client, email);

        using var logout = await PostWithCookieAsync(client, _logout, first.RefreshToken);
        logout.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        using var refresh = await RefreshAsync(client, second.RefreshToken);
        refresh.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-real-token")]
    public async Task Logout_is_idempotent_without_cookie_or_with_unknown_token(string? token)
    {
        using var client = CreateClient();

        using var logout = await PostWithCookieAsync(client, _logout, token);

        logout.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        ShouldDeleteCookie(logout);
    }

    [Fact]
    public async Task Logout_twice_returns_204_both_times()
    {
        using var client = CreateClient();
        var session = await RegisterAndLoginAsync(client);

        using var first = await PostWithCookieAsync(client, _logout, session.RefreshToken);
        using var second = await PostWithCookieAsync(client, _logout, session.RefreshToken);

        first.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        second.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-real-token")]
    public async Task Refresh_without_cookie_or_with_unknown_token_returns_401(string? token)
    {
        using var client = CreateClient();

        using var response = await RefreshAsync(client, token);

        await ShouldBeInvalidRefreshAsync(response);
    }

    [Fact]
    public async Task Expired_refresh_token_returns_401()
    {
        using var client = CreateClient();
        var session = await RegisterAndLoginAsync(client);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var hash = Sha256Hex(session.RefreshToken);
            await db.RefreshTokens.Where(t => t.TokenHash == hash)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.ExpiresAt, DateTimeOffset.UtcNow.AddSeconds(-1)), _ct);
        }

        using var response = await RefreshAsync(client, session.RefreshToken);

        await ShouldBeInvalidRefreshAsync(response);
    }

    [Fact]
    public async Task Refresh_still_works_when_failed_logins_lock_the_account_out()
    {
        // Quyết định G2: lockout do nhập sai mật khẩu chỉ chặn đăng nhập MỚI. Nếu refresh cũng bị chặn thì ai biết email
        // nạn nhân chỉ cần nhập sai 5 lần là đá được họ ra khỏi phiên đang chạy.
        using var client = CreateClient();
        var email = NewEmail();
        var session = await RegisterAndLoginAsync(client, email);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var wrong = await client.PostAsJsonAsync(_login, new { email, password = "Wrong@12345" }, _ct);
            wrong.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            (await users.IsLockedOutAsync((await users.FindByIdAsync(session.UserId.ToString()))!)).ShouldBeTrue();
        }

        using var refreshed = await RefreshAsync(client, session.RefreshToken);

        refreshed.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ReadJsonAsync(refreshed)).GetProperty("user").GetProperty("id").GetGuid().ShouldBe(session.UserId);
        // Lockout vẫn chặn đăng nhập mới, kể cả đúng mật khẩu.
        using var login = await client.PostAsJsonAsync(_login, new { email, password = _password }, _ct);
        login.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Refresh_after_the_user_is_deleted_returns_401()
    {
        using var client = CreateClient();
        var session = await RegisterAndLoginAsync(client);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            (await users.DeleteAsync((await users.FindByIdAsync(session.UserId.ToString()))!)).Succeeded.ShouldBeTrue();
        }

        using var response = await RefreshAsync(client, session.RefreshToken);

        await ShouldBeInvalidRefreshAsync(response);
    }

    [Fact]
    public async Task Refresh_and_logout_from_untrusted_origin_get_403_and_leave_the_session_untouched()
    {
        using var client = CreateClient();
        var session = await RegisterAndLoginAsync(client);

        using var refresh = await PostWithCookieAsync(client, _refresh, session.RefreshToken, origin: "https://evil.test");
        using var logout = await PostWithCookieAsync(client, _logout, session.RefreshToken, origin: "https://evil.test");

        refresh.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        logout.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        refresh.Headers.Contains("Set-Cookie").ShouldBeFalse();
        logout.Headers.Contains("Set-Cookie").ShouldBeFalse();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.RefreshTokens.AsNoTracking().SingleAsync(t => t.UserId == session.UserId, _ct);
            row.RevokedAt.ShouldBeNull(); // không bị xoay vòng, không bị thu hồi
        }

        // Cùng token, gọi từ origin của SPA dev (appsettings.Development.json) → làm mới bình thường.
        using var fromSpa = await PostWithCookieAsync(client, _refresh, session.RefreshToken, origin: "http://localhost:5173");
        fromSpa.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Refresh_issues_access_token_with_the_current_roles()
    {
        using var client = CreateClient();
        var session = await RegisterAndLoginAsync(client);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = await users.FindByIdAsync(session.UserId.ToString());
            (await users.AddToRoleAsync(user!, AppRoles.Admin)).Succeeded.ShouldBeTrue();
        }

        using var response = await RefreshAsync(client, session.RefreshToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await ReadJsonAsync(response);
        Roles(body.GetProperty("user")).ShouldBe(["Admin", "Customer"], ignoreOrder: true);
        new JsonWebToken(body.GetProperty("accessToken").GetString()!).Claims
            .Where(c => c.Type == "role").Select(c => c.Value)
            .ShouldBe(["Admin", "Customer"], ignoreOrder: true);
    }

    private HttpClient CreateClient() =>
        // Không để HttpClient tự quản cookie: test gửi/đọc header Cookie/Set-Cookie trực tiếp.
        factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

    private Task<HttpResponseMessage> RefreshAsync(HttpClient client, string? token) =>
        PostWithCookieAsync(client, _refresh, token);

    private async Task<HttpResponseMessage> PostWithCookieAsync(HttpClient client, string path, string? token, string? origin = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        if (token is not null)
        {
            request.Headers.Add("Cookie", $"{_cookieName}={token}");
        }

        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        return await client.SendAsync(request, _ct);
    }

    private async Task<Session> RegisterAndLoginAsync(HttpClient client, string? email = null)
    {
        email ??= NewEmail();
        using var registered = await factory.RegisterVerifiedAsync(client, new { fullName = "Khách Test", email, password = _password }, _ct);
        registered.StatusCode.ShouldBe(HttpStatusCode.Created);
        return await LoginAsync(client, email);
    }

    private async Task<Session> LoginAsync(HttpClient client, string email)
    {
        using var login = await client.PostAsJsonAsync(_login, new { email, password = _password }, _ct);
        login.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await ReadJsonAsync(login);
        return new Session(
            body.GetProperty("user").GetProperty("id").GetGuid(),
            CookieValue(login.Headers.GetValues("Set-Cookie").Single()));
    }

    /// <summary>Chờ tới khi PostgreSQL có một khoá đang phải đợi (request refresh bị chặn ở UPDATE).</summary>
    private async Task WaitForBlockedLockAsync(Task pending)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (DateTimeOffset.UtcNow < deadline)
        {
            pending.IsCompleted.ShouldBeFalse("Request refresh đã xong trước khi bị chặn ở khoá dòng.");
            var waiting = await db.Database
                .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_locks WHERE NOT granted")
                .SingleAsync(_ct);
            if (waiting > 0)
            {
                return;
            }

            await Task.Delay(20, _ct);
        }

        throw new TimeoutException("Request refresh không bị chặn ở khoá dòng trong 10 giây.");
    }

    private async Task ShouldBeInvalidRefreshAsync(HttpResponseMessage response)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        response.Headers.Contains("Set-Cookie").ShouldBeFalse(); // không phát cookie mới khi thất bại
        var problem = await ReadJsonAsync(response);
        problem.GetProperty("code").GetString().ShouldBe(_invalidRefreshCode);
        problem.GetProperty("title").GetString().ShouldBe("Phiên đăng nhập không hợp lệ hoặc đã hết hạn, vui lòng đăng nhập lại");
    }

    private static void ShouldDeleteCookie(HttpResponseMessage response)
    {
        var setCookie = response.Headers.GetValues("Set-Cookie").ShouldHaveSingleItem();
        setCookie.ShouldStartWith(_cookieName + "=;");
        var attributes = Attributes(setCookie);
        attributes.ShouldContain("expires=thu, 01 jan 1970 00:00:00 gmt");
        attributes.ShouldContain("path=/api/v1/auth");
        attributes.ShouldContain("httponly");
        attributes.ShouldContain("secure");
        attributes.ShouldContain("samesite=strict");
    }

    private async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(_ct);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: _ct);
        return document.RootElement.Clone();
    }

    private static string[] Attributes(string setCookie) =>
        [.. setCookie.Split(';', StringSplitOptions.TrimEntries).Skip(1).Select(a => a.ToLowerInvariant())];

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@example.com";

    private static string CookieValue(string setCookie) =>
        setCookie.Split(';')[0][(_cookieName.Length + 1)..];

    private static string Sha256Hex(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static string?[] Roles(JsonElement user) =>
        [.. user.GetProperty("roles").EnumerateArray().Select(r => r.GetString())];

    private sealed record Session(Guid UserId, string RefreshToken);
}
