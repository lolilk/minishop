using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MiniShop.Api.Security;

namespace MiniShop.Api.IntegrationTests.Auth;

/// <summary>
/// Thay handler Google thật (gọi mạng) bằng handler giả cùng tên scheme và cùng <see cref="GoogleOptions"/> thật của app:
/// vẫn đi qua CallbackPath, state mã hoá, correlation cookie, SignInScheme (cookie tạm) và redirect sang bước hoàn tất.
/// Chỉ bỏ phần đổi code lấy token + gọi userinfo: "Google" trả danh tính qua query của callback.
/// </summary>
internal sealed class FakeGoogleHandler(IOptionsMonitor<GoogleOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : RemoteAuthenticationHandler<GoogleOptions>(options, logger, encoder)
{
    public const string AuthorizationEndpoint = "https://accounts.google.test/o/oauth2/v2/auth";

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        GenerateCorrelationId(properties);
        var state = Options.StateDataFormat.Protect(properties);
        var redirectUri = BuildRedirectUri(Options.CallbackPath);
        Response.Redirect($"{AuthorizationEndpoint}?redirect_uri={Uri.EscapeDataString(redirectUri)}&state={Uri.EscapeDataString(state)}");
        return Task.CompletedTask;
    }

    protected override Task<HandleRequestResult> HandleRemoteAuthenticateAsync()
    {
        var query = Request.Query;
        var properties = Options.StateDataFormat.Unprotect(query["state"]);
        if (properties is null)
        {
            return Task.FromResult(HandleRequestResult.Fail("The oauth state was missing or invalid."));
        }

        if (!ValidateCorrelationId(properties))
        {
            return Task.FromResult(HandleRequestResult.Fail("Correlation failed.", properties));
        }

        if (!string.IsNullOrEmpty(query["error"]))
        {
            return Task.FromResult(HandleRequestResult.Fail("Access was denied by the resource owner or by the remote server.", properties));
        }

        var identity = new ClaimsIdentity(Scheme.Name);
        AddClaim(identity, ClaimTypes.NameIdentifier, query["sub"]);
        AddClaim(identity, ClaimTypes.Email, query["email"]);
        AddClaim(identity, ClaimTypes.Name, query["name"]);
        AddClaim(identity, GoogleLogin.EmailVerifiedClaim, query["email_verified"]);

        return Task.FromResult(HandleRequestResult.Success(
            new AuthenticationTicket(new ClaimsPrincipal(identity), properties, Scheme.Name)));
    }

    private void AddClaim(ClaimsIdentity identity, string type, string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            identity.AddClaim(new Claim(type, value, ClaimValueTypes.String, ClaimsIssuer));
        }
    }
}

/// <summary>Host thật + PostgreSQL, Google bật (client id/secret giả) với <see cref="FakeGoogleHandler"/>.</summary>
public sealed class GoogleLoginApiFactory : AuthApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Authentication:Google:ClientId", "test-client-id.apps.googleusercontent.com");
        builder.UseSetting("Authentication:Google:ClientSecret", "test-only-client-secret");
        builder.UseSetting("RateLimiting:ExternalLogin:PermitLimit", "1000");
        builder.ConfigureTestServices(services => services.Configure<AuthenticationOptions>(
            options => options.SchemeMap[GoogleDefaults.AuthenticationScheme].HandlerType = typeof(FakeGoogleHandler)));
    }
}
