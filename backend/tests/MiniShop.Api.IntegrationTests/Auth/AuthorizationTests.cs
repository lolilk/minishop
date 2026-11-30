using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using MiniShop.Api.IntegrationTests.Api;
using MiniShop.Api.Security;

namespace MiniShop.Api.IntegrationTests.Auth;

/// <summary>
/// F14 + R2 qua HTTP thật: <c>/api/v1/admin/*</c> chỉ cho Admin (Customer → 403, không/sai token → 401, đều là
/// ProblemDetails); policy CustomerOnly; ICurrentUser lấy id từ JWT.
/// </summary>
public sealed class AuthorizationTests(AuthApiFactory factory) : IClassFixture<AuthApiFactory>
{
    private const string _adminPing = "/api/v1/admin/ping";
    private const string _password = "Secret@123";

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Admin_gets_2xx_on_admin_endpoint()
    {
        using var client = factory.CreateClient();
        var token = await LoginAsync(client, "admin@minishop.local", "Admin@123456");

        using var response = await GetAsync(client, _adminPing, token);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Customer_gets_403_problem_on_admin_endpoint()
    {
        using var client = factory.CreateClient();
        var token = await RegisterAndLoginCustomerAsync(client);

        using var response = await GetAsync(client, _adminPing, token);

        var problem = await ShouldBeProblemAsync(response, HttpStatusCode.Forbidden);
        problem.GetProperty("title").GetString().ShouldBe("Forbidden");
    }

    [Fact]
    public async Task Seeded_customer_gets_403_on_admin_endpoint()
    {
        using var client = factory.CreateClient();
        var token = await LoginAsync(client, "customer@minishop.local", "Customer@123456");

        using var response = await GetAsync(client, _adminPing, token);

        await ShouldBeProblemAsync(response, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Missing_token_gets_401_problem_with_bearer_challenge()
    {
        using var client = factory.CreateClient();

        using var response = await GetAsync(client, _adminPing, accessToken: null);

        await ShouldBeProblemAsync(response, HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.ShouldContain(h => h.Scheme == "Bearer");
    }

    public static TheoryData<string> InvalidTokens => new()
    {
        "not-a-jwt",
        Jwt(TimeSpan.FromMinutes(-10), ApiFactory.TestSigningKey, "Admin"),                                 // hết hạn
        Jwt(TimeSpan.FromMinutes(10), "another-signing-key-0123456789-abcdefghijklmnop", "Admin"),           // sai khoá ký
        Jwt(TimeSpan.FromMinutes(10), ApiFactory.TestSigningKey, "Admin", audience: "someone-else"),         // sai audience
    };

    [Theory]
    [MemberData(nameof(InvalidTokens))]
    public async Task Invalid_token_gets_401_problem(string token)
    {
        using var client = factory.CreateClient();

        using var response = await GetAsync(client, _adminPing, token);

        await ShouldBeProblemAsync(response, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Correctly_signed_token_with_admin_role_is_accepted()
    {
        // Đối chứng cho test trên: cùng cách tạo token, đúng khoá + audience + còn hạn → qua được AdminOnly.
        using var client = factory.CreateClient();

        using var response = await GetAsync(client, _adminPing, Jwt(TimeSpan.FromMinutes(10), ApiFactory.TestSigningKey, "Admin"));

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Current_user_id_comes_from_the_token_subject()
    {
        using var client = factory.CreateClient();
        var token = await RegisterAndLoginCustomerAsync(client);

        using var response = await GetAsync(client, ProbeEndpoints.WhoAmI, token);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var whoAmI = (await response.Content.ReadFromJsonAsync<WhoAmIResponse>(_ct))!;
        whoAmI.UserId.ShouldBe(Guid.Parse(new JsonWebToken(token).Subject));
        whoAmI.IsCustomer.ShouldBeTrue();
        whoAmI.IsAdmin.ShouldBeFalse();
    }

    [Theory]
    [InlineData(AuthorizationPolicies.CustomerOnly, "Customer", true)]
    [InlineData(AuthorizationPolicies.CustomerOnly, "Admin", false)]
    [InlineData(AuthorizationPolicies.AdminOnly, "Admin", true)]
    [InlineData(AuthorizationPolicies.AdminOnly, "Customer", false)]
    public async Task Role_policies_require_the_matching_role(string policy, string role, bool expected)
    {
        var authorization = factory.Services.GetRequiredService<IAuthorizationService>();
        var user = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("sub", Guid.CreateVersion7().ToString()), new Claim("role", role)], "Bearer", "sub", "role"));

        var result = await authorization.AuthorizeAsync(user, policy);

        result.Succeeded.ShouldBe(expected);
    }

    [Theory]
    [InlineData(AuthorizationPolicies.CustomerOnly)]
    [InlineData(AuthorizationPolicies.AdminOnly)]
    public async Task Role_policies_reject_anonymous_user(string policy)
    {
        var authorization = factory.Services.GetRequiredService<IAuthorizationService>();

        var result = await authorization.AuthorizeAsync(new ClaimsPrincipal(new ClaimsIdentity()), policy);

        result.Succeeded.ShouldBeFalse();
    }

    private async Task<HttpResponseMessage> GetAsync(HttpClient client, string path, string? accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (accessToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        return await client.SendAsync(request, _ct);
    }

    private async Task<string> RegisterAndLoginCustomerAsync(HttpClient client)
    {
        var email = $"user-{Guid.NewGuid():N}@example.com";
        using var registered = await factory.RegisterVerifiedAsync(client, new { fullName = "Khách Test", email, password = _password }, _ct);
        registered.StatusCode.ShouldBe(HttpStatusCode.Created);
        return await LoginAsync(client, email, _password);
    }

    private async Task<string> LoginAsync(HttpClient client, string email, string password)
    {
        using var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password }, _ct);
        login.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await login.Content.ReadFromJsonAsync<JsonElement>(_ct);
        return body.GetProperty("accessToken").GetString()!;
    }

    private async Task<JsonElement> ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        response.StatusCode.ShouldBe(status);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(_ct);
        problem.GetProperty("status").GetInt32().ShouldBe((int)status);
        problem.TryGetProperty("traceId", out _).ShouldBeTrue();
        return problem;
    }

    private static string Jwt(TimeSpan lifetime, string signingKey, string role, string audience = "minishop-web")
    {
        var now = DateTime.UtcNow;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "minishop-api",
            Audience = audience,
            Claims = new Dictionary<string, object> { ["sub"] = Guid.CreateVersion7().ToString(), ["role"] = role },
            IssuedAt = now.Add(lifetime).AddMinutes(-15),
            NotBefore = now.Add(lifetime).AddMinutes(-15),
            Expires = now.Add(lifetime),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)), SecurityAlgorithms.HmacSha256),
        });
    }
}
