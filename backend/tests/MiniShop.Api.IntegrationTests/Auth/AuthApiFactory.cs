using Microsoft.AspNetCore.Hosting;
using MiniShop.Api.IntegrationTests.Api;
using MiniShop.Api.IntegrationTests.Persistence;
using Testcontainers.PostgreSql;

namespace MiniShop.Api.IntegrationTests.Auth;

/// <summary>
/// Host thật + PostgreSQL thật (Testcontainers, cùng image với compose). Schema tạo bằng migrate-on-startup như khi
/// chạy dev; seed tạo admin/customer. Rate limit login/register nâng cao để các test không chặn lẫn nhau
/// (giới hạn mặc định được kiểm riêng ở <see cref="LoginRateLimitTests"/> và <see cref="RegisterRateLimitTests"/>).
/// </summary>
public class AuthApiFactory : ApiFactory, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17.12-alpine").Build();

    public ValueTask InitializeAsync() => new(_postgres.StartAndWaitUntilReachableAsync());

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("ConnectionStrings:Postgres", _postgres.GetConnectionString());
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.UseSetting("RateLimiting:Login:PermitLimit", "1000");
        builder.UseSetting("RateLimiting:Register:PermitLimit", "1000");
    }
}

/// <summary>Như <see cref="AuthApiFactory"/> nhưng bật <c>Registration:RequireEmailVerification</c> (đăng ký 2 bước có OTP).</summary>
public sealed class EmailVerificationAuthApiFactory : AuthApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Registration:RequireEmailVerification", "true");
    }
}
