using Microsoft.Extensions.Options;
using MiniShop.Api.IntegrationTests.Api;

namespace MiniShop.Api.IntegrationTests.Auth;

/// <summary>
/// Thiếu khoá ký JWT (ngoài Development không có giá trị mặc định) thì app dừng ngay lúc khởi động.
/// Dùng <see cref="StandaloneApp"/> thay vì WebApplicationFactory để kết quả tất định (xem remarks ở đó).
/// </summary>
public sealed class JwtConfigurationTests
{
    [Fact]
    public async Task App_refuses_to_start_without_jwt_signing_key()
    {
        await using var app = StandaloneApp.Build(new Dictionary<string, string?> { ["Jwt:SigningKey"] = "" });

        var exception = await Should.ThrowAsync<OptionsValidationException>(() => app.StartAsync(TestContext.Current.CancellationToken));

        exception.Message.ShouldContain("SigningKey");
    }

    [Fact]
    public async Task App_starts_with_a_valid_jwt_signing_key()
    {
        await using var app = StandaloneApp.Build(new Dictionary<string, string?>());

        await app.StartAsync(TestContext.Current.CancellationToken);
        await app.StopAsync(TestContext.Current.CancellationToken);
    }
}
