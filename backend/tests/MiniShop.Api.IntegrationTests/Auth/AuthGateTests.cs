using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MiniShop.Api.IntegrationTests.Api;
using MiniShop.Infrastructure.Persistence;

namespace MiniShop.Api.IntegrationTests.Auth;

/// <summary>
/// Bổ sung ở cổng G2 (F5, F6, F14, R2): client không tự nâng quyền hay chọn id khi đăng ký, email đăng nhập được
/// chuẩn hoá, và refresh token (cookie) không dùng thay access token được. HTTP thật + PostgreSQL thật.
/// </summary>
public sealed class AuthGateTests(AuthApiFactory factory) : IClassFixture<AuthApiFactory>
{
    private const string _register = "/api/v1/auth/register";
    private const string _login = "/api/v1/auth/login";
    private const string _adminPing = "/api/v1/admin/ping";
    private const string _password = "Secret@123";
    private const string _cookieName = "ms_refresh";
    private static readonly string[] _adminRole = ["Admin"];

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Register_ignores_client_supplied_roles_and_ids_so_new_account_is_customer_only()
    {
        using var client = CreateClient();
        var email = NewEmail();
        var chosenId = Guid.NewGuid();

        // Mass assignment: kẻ tấn công gửi thêm role/id; server phải bỏ qua mọi trường ngoài hợp đồng.
        using var registered = await factory.RegisterVerifiedAsync(client, new
        {
            fullName = "Kẻ Leo Thang",
            email,
            password = _password,
            roles = _adminRole,
            role = "Admin",
            id = chosenId,
            userId = chosenId,
            customerId = chosenId,
        }, _ct);

        registered.StatusCode.ShouldBe(HttpStatusCode.Created);
        var user = await ReadJsonAsync(registered);
        user.GetProperty("id").GetGuid().ShouldNotBe(chosenId);
        Roles(user).ShouldBe(["Customer"]);

        using var login = await client.PostAsJsonAsync(_login, new { email, password = _password }, _ct);
        login.StatusCode.ShouldBe(HttpStatusCode.OK);
        var accessToken = (await ReadJsonAsync(login)).GetProperty("accessToken").GetString()!;
        using var admin = await GetAsync(client, _adminPing, accessToken);
        admin.StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var roleNames = await (
            from ur in db.UserRoles
            join r in db.Roles on ur.RoleId equals r.Id
            where ur.UserId == user.GetProperty("id").GetGuid()
            select r.Name).ToListAsync(_ct);
        roleNames.ShouldBe(["Customer"]);
    }

    [Fact]
    public async Task Login_accepts_email_with_different_case_and_surrounding_spaces()
    {
        using var client = CreateClient();
        var email = NewEmail();
        using var registered = await factory.RegisterVerifiedAsync(client, new { fullName = "Khách", email, password = _password }, _ct);
        registered.StatusCode.ShouldBe(HttpStatusCode.Created);

        using var login = await client.PostAsJsonAsync(_login, new { email = "  " + email.ToUpperInvariant() + " ", password = _password }, _ct);

        login.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ReadJsonAsync(login)).GetProperty("user").GetProperty("email").GetString().ShouldBe(email);
    }

    [Fact]
    public async Task Refresh_token_from_cookie_is_not_accepted_as_bearer_access_token()
    {
        using var client = CreateClient();
        var email = NewEmail();
        using var registered = await factory.RegisterVerifiedAsync(client, new { fullName = "Khách", email, password = _password }, _ct);
        registered.StatusCode.ShouldBe(HttpStatusCode.Created);
        using var login = await client.PostAsJsonAsync(_login, new { email, password = _password }, _ct);
        login.StatusCode.ShouldBe(HttpStatusCode.OK);
        var refreshToken = login.Headers.GetValues("Set-Cookie").Single().Split(';')[0][(_cookieName.Length + 1)..];

        using var response = await GetAsync(client, ProbeEndpoints.WhoAmI, refreshToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var me = (await response.Content.ReadFromJsonAsync<WhoAmIResponse>(_ct))!;
        me.UserId.ShouldBeNull(); // không xác thực được → ẩn danh
        using var admin = await GetAsync(client, _adminPing, refreshToken);
        admin.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private HttpClient CreateClient() =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

    private async Task<HttpResponseMessage> GetAsync(HttpClient client, string path, string accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return await client.SendAsync(request, _ct);
    }

    private async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(_ct);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: _ct);
        return document.RootElement.Clone();
    }

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@example.com";

    private static string?[] Roles(JsonElement user) =>
        [.. user.GetProperty("roles").EnumerateArray().Select(r => r.GetString())];
}
