using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using MiniShop.Infrastructure.Identity;

namespace MiniShop.Api.IntegrationTests.Auth;

/// <summary>
/// Cấu hình mặc định (<c>Registration:RequireEmailVerification</c> = false): <c>/register</c> tạo tài khoản Customer ngay
/// (201), không gửi email, không có đăng ký chờ; đăng nhập được liền. Luồng có OTP ở <see cref="RegistrationOtpTests"/>.
/// </summary>
public sealed class DirectRegistrationTests(AuthApiFactory factory) : IClassFixture<AuthApiFactory>
{
    private const string _password = "Secret@123";

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Register_creates_customer_immediately_without_sending_email()
    {
        using var client = factory.CreateClient();
        var email = NewEmail();

        using var registered = await client.PostAsJsonAsync(
            RegistrationFlow.Register,
            new { fullName = "  Nguyễn Văn B ", email = "  " + email.ToUpperInvariant(), password = _password },
            _ct);

        registered.StatusCode.ShouldBe(HttpStatusCode.Created);
        var body = await registered.Content.ReadFromJsonAsync<JsonElement>(_ct);
        body.GetProperty("email").GetString().ShouldBe(email);
        body.GetProperty("fullName").GetString().ShouldBe("Nguyễn Văn B");
        body.GetProperty("roles").EnumerateArray().Select(r => r.GetString()).ShouldBe(["Customer"]);

        factory.Emails.SentTo(email).ShouldBeEmpty();
        factory.PendingRegistrations.Contains(email).ShouldBeFalse();

        using (var scope = factory.Services.CreateScope())
        {
            var user = (await scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>().FindByEmailAsync(email))
                .ShouldNotBeNull();
            user.EmailConfirmed.ShouldBeFalse(); // chưa xác thực email — chỉ luồng OTP mới đặt true
        }

        using var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = _password }, _ct);
        login.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Register_twice_with_same_email_returns_400_on_email_field()
    {
        using var client = factory.CreateClient();
        var email = NewEmail();
        var body = new { fullName = "A", email, password = _password };

        using var first = await client.PostAsJsonAsync(RegistrationFlow.Register, body, _ct);
        first.StatusCode.ShouldBe(HttpStatusCode.Created);

        using var second = await client.PostAsJsonAsync(RegistrationFlow.Register, body, _ct);

        second.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await second.Content.ReadFromJsonAsync<JsonElement>(_ct);
        problem.GetProperty("errors").GetProperty("email")[0].GetString().ShouldBe("Email đã được sử dụng.");
    }

    private static string NewEmail() => $"direct-{Guid.NewGuid():N}@test.local";
}
