using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using MiniShop.Api.IntegrationTests.Auth;
using MiniShop.Application.Abstractions;

namespace MiniShop.Api.IntegrationTests.Api;

/// <summary>
/// Host thật của MiniShop.Api (Program.cs) chạy in-memory. Không cần PostgreSQL: các test khung API không chạm DB,
/// nên tắt migrate/seed và chỉ cấp connection string để dựng DbContext. Thêm <see cref="ProbeEndpoints"/> để ném
/// exception có kiểm soát XUYÊN QUA pipeline thật (exception handler, correlation id, ProblemDetails).
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>
{
    /// <summary>Khoá ký JWT chỉ dùng trong test (môi trường Production không có khoá dev trong appsettings).</summary>
    public const string TestSigningKey = "test-only-signing-key-0123456789-abcdefghijklmnop";

    private readonly string _environment;

    public ApiFactory()
        : this(Environments.Development)
    {
    }

    protected ApiFactory(string environment) => _environment = environment;

    /// <summary>Hộp thư giả của host này: mọi email (mã OTP đăng ký) "đã gửi" — không có SMTP trong test.</summary>
    public CapturingEmailSender Emails { get; } = new();

    /// <summary>
    /// Đăng ký chờ trong bộ nhớ (host test mặc định không có Redis). Factory có Redis thật vẫn dùng bản này để test
    /// auth không phụ thuộc Redis; bản Redis được kiểm riêng.
    /// </summary>
    public InMemoryPendingRegistrationStore PendingRegistrations { get; } = new(TimeProvider.System);

    /// <summary>Thư mục kho file riêng của host này (tạm, xoá khi dispose) — không ghi vào thư mục làm việc.</summary>
    public string UploadsRoot { get; } = Path.Combine(Path.GetTempPath(), "minishop-tests", $"uploads-{Guid.NewGuid():N}");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_environment);
        builder.UseSetting("ConnectionStrings:Postgres", "Host=localhost;Database=unused");
        // Không dùng Redis dev của appsettings.Development.json: HybridCache chỉ L1. Test L2 dùng Redis Testcontainers.
        builder.UseSetting("ConnectionStrings:Redis", string.Empty);
        builder.UseSetting("Database:MigrateOnStartup", "false");
        builder.UseSetting("Jwt:SigningKey", TestSigningKey);
        builder.UseSetting("FileStorage:RootPath", UploadsRoot);
        // Smtp:Host bắt buộc lúc khởi động; test không gửi mail thật (IEmailSender bị thay bên dưới).
        builder.UseSetting("Smtp:Host", "smtp.invalid");
        builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, ProbeEndpoints>());
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Emails);
            services.RemoveAll<IPendingRegistrationStore>();
            services.AddSingleton<IPendingRegistrationStore>(PendingRegistrations);
        });
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        if (Directory.Exists(UploadsRoot))
        {
            Directory.Delete(UploadsRoot, recursive: true);
        }

        GC.SuppressFinalize(this);
    }
}

/// <summary>Cùng host nhưng môi trường Production: OpenAPI/Scalar phải tắt.</summary>
public sealed class ProductionApiFactory() : ApiFactory(Environments.Production);
