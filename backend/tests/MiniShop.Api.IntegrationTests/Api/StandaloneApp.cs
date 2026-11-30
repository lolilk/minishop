using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MiniShop.Api.Health;
using MiniShop.Api.Security;
using MiniShop.Application;
using MiniShop.Application.Abstractions;
using MiniShop.Infrastructure;

namespace MiniShop.Api.IntegrationTests.Api;

/// <summary>
/// Dựng host bằng đúng chuỗi đăng ký service của Program.cs (môi trường Production, server in-memory) để kiểm lỗi
/// cấu hình lúc khởi động (<c>ValidateOnStart</c>).
/// </summary>
/// <remarks>
/// Không dùng WebApplicationFactory cho các test "app không khởi động được": khi host start lỗi, Program.Main (chạy
/// trên luồng riêng) tự dispose host trong lúc DeferredHost của WebApplicationFactory còn đọc <c>host.Services</c>
/// → thỉnh thoảng nhận <see cref="ObjectDisposedException"/> thay cho lỗi cấu hình (test flaky ở T2.2).
/// </remarks>
internal static class StandaloneApp
{
    public static WebApplication Build(IReadOnlyDictionary<string, string?> overrides)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production,
            ContentRootPath = AppContext.BaseDirectory,
        });

        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Postgres"] = "Host=localhost;Database=unused",
            ["Jwt:Issuer"] = "minishop-api",
            ["Jwt:Audience"] = "minishop-web",
            ["Jwt:SigningKey"] = ApiFactory.TestSigningKey,
            ["Smtp:Host"] = "smtp.invalid",
        };
        foreach (var (key, value) in overrides)
        {
            settings[key] = value;
        }

        builder.Configuration.AddInMemoryCollection(settings);
        builder.WebHost.UseTestServer();
        builder.Services.AddApplication();
        builder.Services.AddInfrastructure(builder.Configuration);
        builder.Services.AddApi(builder.Configuration);
        builder.Services.AddApiHealthChecks(builder.Configuration);
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<ICurrentUser, HttpContextCurrentUser>();
        return builder.Build();
    }
}
