using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MiniShop.Api.Security;
using MiniShop.Infrastructure.Identity;

namespace MiniShop.Api.IntegrationTests.Auth;

/// <summary>
/// N11 qua HTTP thật trên PostgreSQL: chuỗi redirect <c>/auth/google</c> → "Google" (<see cref="FakeGoogleHandler"/>) →
/// <c>/auth/google/callback</c> → <c>/auth/google/complete</c> → <c>returnUrl</c>, với cookie đi lại như trình duyệt.
/// Mỗi test dùng email/sub riêng nên không phụ thuộc thứ tự chạy.
/// </summary>
public sealed class GoogleLoginTests(GoogleLoginApiFactory factory) : IClassFixture<GoogleLoginApiFactory>
{
    private const string _start = "/api/v1/auth/google";
    private const string _complete = "/api/v1/auth/google/complete";
    private const string _password = "Secret@123";

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("""{"sub":"109","email":"a@gmail.com","email_verified":true,"name":"Khách A"}""", "true")]
    [InlineData("""{"sub":"109","email":"a@gmail.com","email_verified":false,"name":"Khách A"}""", "false")]
    [InlineData("""{"id":"109","email":"a@gmail.com","verified_email":true,"name":"Khách A"}""", "true")]
    public void Real_google_options_use_the_registered_callback_lax_correlation_and_map_email_verified(string userInfo, string verified)
    {
        var options = factory.Services.GetRequiredService<IOptionsMonitor<GoogleOptions>>().Get(GoogleDefaults.AuthenticationScheme);

        options.CallbackPath.Value.ShouldBe("/api/v1/auth/google/callback");
        options.SignInScheme.ShouldBe(GoogleLogin.ExternalCookieScheme);
        options.UsePkce.ShouldBeTrue();
        options.CorrelationCookie.SameSite.ShouldBe(SameSiteMode.Lax);
        options.CorrelationCookie.SecurePolicy.ShouldBe(CookieSecurePolicy.SameAsRequest);

        // Chạy đúng ClaimActions mà handler Google thật áp lên JSON userinfo (v3: sub/email_verified, v2: id/verified_email).
        using var json = JsonDocument.Parse(userInfo);
        var identity = new ClaimsIdentity(GoogleDefaults.AuthenticationScheme);
        foreach (var action in options.ClaimActions)
        {
            action.Run(json.RootElement, identity, GoogleDefaults.AuthenticationScheme);
        }

        identity.FindFirst(ClaimTypes.NameIdentifier)!.Value.ShouldBe("109");
        identity.FindFirst(ClaimTypes.Email)!.Value.ShouldBe("a@gmail.com");
        identity.FindFirst(ClaimTypes.Name)!.Value.ShouldBe("Khách A");
        identity.FindFirst(GoogleLogin.EmailVerifiedClaim)!.Value.ShouldBe(verified);
    }

    [Fact]
    public async Task New_google_user_becomes_a_passwordless_customer_and_lands_on_return_url_with_refresh_cookie()
    {
        using var browser = NewBrowser();
        var sub = NewSub();
        var email = NewEmail();

        var landing = await browser.LoginWithGoogleAsync("/orders?page=2", sub, email, emailVerified: true, name: "Nguyễn Google");

        landing.Location.ShouldBe("/orders?page=2");
        var cookie = browser.SetCookies.Single(c => c.StartsWith(RefreshTokenCookie.Name + "=", StringComparison.Ordinal));
        var attributes = Attributes(cookie);
        attributes.ShouldContain("httponly");
        attributes.ShouldContain("secure");
        attributes.ShouldContain("samesite=strict");
        attributes.ShouldContain("path=/api/v1/auth");

        // SPA gọi /auth/refresh như khi F5: phiên thuộc tài khoản Customer vừa tạo.
        var session = await browser.RefreshAsync(_ct);
        session.GetProperty("user").GetProperty("email").GetString().ShouldBe(email);
        session.GetProperty("user").GetProperty("fullName").GetString().ShouldBe("Nguyễn Google");
        session.GetProperty("user").GetProperty("roles").EnumerateArray().Select(r => r.GetString()).ShouldBe(["Customer"]);

        await using var scope = factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = (await users.FindByLoginAsync("Google", sub)).ShouldNotBeNull();
        user.Email.ShouldBe(email);
        user.EmailConfirmed.ShouldBeTrue();
        (await users.HasPasswordAsync(user)).ShouldBeFalse();
    }

    [Fact]
    public async Task Returning_google_user_is_found_by_provider_key_not_by_email()
    {
        var sub = NewSub();
        using var first = NewBrowser();
        await first.LoginWithGoogleAsync("/", sub, NewEmail(), emailVerified: true);
        var firstUserId = (await first.RefreshAsync(_ct)).GetProperty("user").GetProperty("id").GetGuid();

        using var second = NewBrowser();
        var landing = await second.LoginWithGoogleAsync("/", sub, NewEmail(), emailVerified: true);

        landing.Location.ShouldBe("/");
        (await second.RefreshAsync(_ct)).GetProperty("user").GetProperty("id").GetGuid().ShouldBe(firstUserId);
    }

    [Fact]
    public async Task Verified_google_email_of_an_existing_customer_links_to_that_account()
    {
        var email = NewEmail();
        var customerId = await RegisterAsync(email);
        var sub = NewSub();
        using var browser = NewBrowser();

        var landing = await browser.LoginWithGoogleAsync("/cart", sub, email.ToUpperInvariant(), emailVerified: true);

        landing.Location.ShouldBe("/cart");
        (await browser.RefreshAsync(_ct)).GetProperty("user").GetProperty("id").GetGuid().ShouldBe(customerId);
        await using var scope = factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        (await users.FindByLoginAsync("Google", sub)).ShouldNotBeNull().Id.ShouldBe(customerId);
        (await users.FindByIdAsync(customerId.ToString())).ShouldNotBeNull().PasswordHash.ShouldNotBeNull(); // mật khẩu cũ vẫn dùng được
    }

    [Fact]
    public async Task Unverified_google_email_of_an_existing_customer_is_rejected_and_not_linked()
    {
        var email = NewEmail();
        await RegisterAsync(email);
        var sub = NewSub();
        using var browser = NewBrowser();

        var landing = await browser.LoginWithGoogleAsync("/", sub, email, emailVerified: false);

        landing.Location.ShouldBe("/login?error=" + GoogleLogin.FailedError);
        browser.SetCookies.ShouldNotContain(c => c.StartsWith(RefreshTokenCookie.Name + "=", StringComparison.Ordinal));
        await using var scope = factory.Services.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>().FindByLoginAsync("Google", sub)).ShouldBeNull();
    }

    [Fact]
    public async Task Admin_email_is_rejected_with_google_not_allowed()
    {
        using var browser = NewBrowser();

        var landing = await browser.LoginWithGoogleAsync("/admin", NewSub(), "admin@minishop.local", emailVerified: true);

        landing.Location.ShouldBe("/login?error=" + GoogleLogin.NotAllowedError);
        browser.SetCookies.ShouldNotContain(c => c.StartsWith(RefreshTokenCookie.Name + "=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Locked_out_customer_is_rejected_with_google_locked_out()
    {
        var email = NewEmail();
        await RegisterAsync(email);
        using var api = factory.CreateClient();
        for (var i = 0; i < 5; i++) // MaxFailedAccessAttempts = 5 → khoá tạm
        {
            using var wrong = await api.PostAsJsonAsync("/api/v1/auth/login", new { email, password = "Wrong@123" }, _ct);
            wrong.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        using var browser = NewBrowser();
        var landing = await browser.LoginWithGoogleAsync("/", NewSub(), email, emailVerified: true);

        landing.Location.ShouldBe("/login?error=" + GoogleLogin.LockedOutError);
    }

    [Theory]
    [InlineData("//evil.example")]
    [InlineData("https://evil.example/")]
    [InlineData("/\\evil.example")]
    [InlineData("orders")]
    public async Task Foreign_return_url_is_replaced_by_root(string returnUrl)
    {
        using var browser = NewBrowser();

        var landing = await browser.LoginWithGoogleAsync(returnUrl, NewSub(), NewEmail(), emailVerified: true);

        landing.Location.ShouldBe("/");
    }

    [Fact]
    public async Task Challenge_redirects_to_google_with_callback_on_the_request_host_and_lax_correlation_cookie()
    {
        using var browser = NewBrowser();

        // Host như khi đi qua proxy Vite (changeOrigin:false) hoặc nginx (Host $http_host): redirect_uri phải theo Host này.
        using var challenge = await browser.GetAsync(_start + "?returnUrl=/", _ct, host: "localhost:5173");

        challenge.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var location = challenge.Headers.Location!.ToString();
        location.ShouldStartWith(FakeGoogleHandler.AuthorizationEndpoint);
        QueryHelpers.ParseQuery(new Uri(location).Query)["redirect_uri"].ToString()
            .ShouldBe("https://localhost:5173" + GoogleLogin.CallbackPath);
        var correlation = browser.SetCookies.Single(c => c.StartsWith(".AspNetCore.Correlation.", StringComparison.Ordinal));
        Attributes(correlation).ShouldContain("samesite=lax");
        Attributes(correlation).ShouldContain("httponly");
    }

    [Fact]
    public async Task External_cookie_is_temporary_lax_httponly_and_cleared_after_completion()
    {
        using var browser = NewBrowser();

        await browser.LoginWithGoogleAsync("/", NewSub(), NewEmail(), emailVerified: true);

        var issued = browser.SetCookies.First(c => c.StartsWith(GoogleLogin.ExternalCookieName + "=", StringComparison.Ordinal));
        Attributes(issued).ShouldContain("samesite=lax");
        Attributes(issued).ShouldContain("httponly");
        Attributes(issued).ShouldContain("path=/api/v1/auth/google");
        browser.HasCookie(GoogleLogin.ExternalCookieName).ShouldBeFalse(); // complete đã SignOut (Expires 1970)
    }

    [Fact]
    public async Task User_cancelling_at_google_goes_back_to_login_with_google_failed()
    {
        using var browser = NewBrowser();
        using var challenge = await browser.GetAsync(_start + "?returnUrl=/", _ct);
        var state = QueryHelpers.ParseQuery(challenge.Headers.Location!.Query)["state"].ToString();

        using var callback = await browser.GetAsync($"{GoogleLogin.CallbackPath}?error=access_denied&state={Uri.EscapeDataString(state)}", _ct);

        callback.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        callback.Headers.Location!.ToString().ShouldBe("/login?error=" + GoogleLogin.FailedError);
    }

    [Fact]
    public async Task Callback_without_the_correlation_cookie_is_rejected()
    {
        // Login CSRF: kẻ tấn công gửi cho nạn nhân link callback mang state của CHÍNH nó — trình duyệt nạn nhân không có
        // correlation cookie tương ứng nên handler từ chối.
        using var attacker = NewBrowser();
        using var challenge = await attacker.GetAsync(_start + "?returnUrl=/", _ct);
        var state = QueryHelpers.ParseQuery(challenge.Headers.Location!.Query)["state"].ToString();

        using var victim = NewBrowser();
        using var callback = await victim.GetAsync(
            $"{GoogleLogin.CallbackPath}?state={Uri.EscapeDataString(state)}&sub={NewSub()}&email={NewEmail()}&email_verified=true", _ct);

        callback.Headers.Location!.ToString().ShouldBe("/login?error=" + GoogleLogin.FailedError);
        victim.SetCookies.ShouldNotContain(c => c.StartsWith(GoogleLogin.ExternalCookieName + "=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Complete_without_external_cookie_goes_back_to_login_with_google_failed()
    {
        using var browser = NewBrowser();

        using var response = await browser.GetAsync(_complete, _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().ShouldBe("/login?error=" + GoogleLogin.FailedError);
        browser.SetCookies.ShouldNotContain(c => c.StartsWith(RefreshTokenCookie.Name + "=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Google_identity_without_email_is_rejected_with_google_failed()
    {
        using var browser = NewBrowser();

        var landing = await browser.LoginWithGoogleAsync("/", NewSub(), email: null, emailVerified: false);

        landing.Location.ShouldBe("/login?error=" + GoogleLogin.FailedError);
    }

    private GoogleBrowser NewBrowser() =>
        new(factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false, // tự giữ cookie để đọc được Set-Cookie (thuộc tính SameSite, Path…)
            BaseAddress = new Uri("https://localhost"),
        }));

    private async Task<Guid> RegisterAsync(string email)
    {
        using var client = factory.CreateClient();
        using var response = await factory.RegisterVerifiedAsync(client, new { fullName = "Khách Có Sẵn", email, password = _password }, _ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(_ct)).GetProperty("id").GetGuid();
    }

    private static string[] Attributes(string setCookie) =>
        [.. setCookie.Split(';', StringSplitOptions.TrimEntries).Skip(1).Select(a => a.ToLowerInvariant())];

    private static string NewSub() => $"sub-{Guid.NewGuid():N}";

    private static string NewEmail() => $"google-{Guid.NewGuid():N}@example.com";
}

/// <summary>"Trình duyệt" tối thiểu: giữ cookie theo tên, đi từng bước redirect để test kiểm từng chặng.</summary>
internal sealed class GoogleBrowser(HttpClient client) : IDisposable
{
    private readonly Dictionary<string, string> _cookies = new(StringComparer.Ordinal);

    public List<string> SetCookies { get; } = [];

    public bool HasCookie(string name) => _cookies.ContainsKey(name);

    public void Dispose() => client.Dispose();

    public async Task<HttpResponseMessage> GetAsync(string url, CancellationToken ct, string? host = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (host is not null)
        {
            request.Headers.Host = host;
        }

        AttachCookies(request);
        var response = await client.SendAsync(request, ct);
        Remember(response);
        return response;
    }

    /// <summary>Đi hết chuỗi: start → "Google" → callback → complete. Trả Location cuối cùng (về SPA).</summary>
    public async Task<(HttpStatusCode Status, string Location)> LoginWithGoogleAsync(
        string returnUrl, string sub, string? email, bool emailVerified, string name = "Khách Google")
    {
        var ct = TestContext.Current.CancellationToken;
        using var challenge = await GetAsync("/api/v1/auth/google?returnUrl=" + Uri.EscapeDataString(returnUrl), ct);
        challenge.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var state = QueryHelpers.ParseQuery(challenge.Headers.Location!.Query)["state"].ToString();

        var identity = new Dictionary<string, string?>
        {
            ["code"] = "fake-code",
            ["state"] = state,
            ["sub"] = sub,
            ["email"] = email,
            ["email_verified"] = emailVerified ? "true" : "false",
            ["name"] = name,
        };
        using var callback = await GetAsync(QueryHelpers.AddQueryString(GoogleLogin.CallbackPath, identity.Where(p => p.Value is not null)), ct);
        callback.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        callback.Headers.Location!.ToString().ShouldBe(GoogleLogin.CompletePath);

        using var complete = await GetAsync(GoogleLogin.CompletePath, ct);
        complete.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        return (complete.StatusCode, complete.Headers.Location!.ToString());
    }

    public async Task<JsonElement> RefreshAsync(CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/refresh");
        AttachCookies(request);
        using var response = await client.SendAsync(request, ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        Remember(response);
        return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
    }

    private void AttachCookies(HttpRequestMessage request)
    {
        if (_cookies.Count > 0)
        {
            request.Headers.Add("Cookie", string.Join("; ", _cookies.Select(c => $"{c.Key}={c.Value}")));
        }
    }

    private void Remember(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var values))
        {
            return;
        }

        foreach (var setCookie in values)
        {
            SetCookies.Add(setCookie);
            var pair = setCookie.Split(';')[0];
            var separator = pair.IndexOf('=', StringComparison.Ordinal);
            var name = pair[..separator];
            var value = pair[(separator + 1)..];
            var expired = setCookie.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase);
            if (value.Length == 0 || expired)
            {
                _cookies.Remove(name);
            }
            else
            {
                _cookies[name] = value;
            }
        }
    }
}
