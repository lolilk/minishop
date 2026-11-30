using System.Net;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MiniShop.Api.IntegrationTests.Api;
using MiniShop.Api.Security;
using MiniShop.Infrastructure.Identity;

namespace MiniShop.Api.IntegrationTests.Security;

/// <summary>
/// T6.2: cấu hình mặc định NGOÀI Development (chỉ <c>appsettings.json</c>, như container sau nginx) vẫn an toàn —
/// <c>Cors:AllowedOrigins</c> rỗng không mở CORS cho ai, request cùng origin vẫn refresh được, lỗi 500 không lộ chi tiết.
/// </summary>
public sealed class ProductionHardeningTests(ProductionApiFactory factory) : IClassFixture<ProductionApiFactory>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("http://localhost:5173")] // origin Vite dev: chỉ có trong appsettings.Development.json
    [InlineData("https://evil.test")]
    public async Task Empty_allowed_origins_grants_cors_to_no_origin(string origin)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/v1/auth/login");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "POST");

        using var response = await client.SendAsync(request, _ct);

        response.Headers.Contains("Access-Control-Allow-Origin").ShouldBeFalse();
        response.Headers.Contains("Access-Control-Allow-Credentials").ShouldBeFalse();
    }

    [Theory]
    [InlineData("http://localhost", null, HttpStatusCode.Unauthorized)]          // Origin trùng Host (nginx giữ $http_host)
    [InlineData("http://shop.example", "same-origin", HttpStatusCode.Unauthorized)]
    [InlineData("https://evil.test", "cross-site", HttpStatusCode.Forbidden)]
    public async Task Same_origin_refresh_reaches_the_handler_and_cross_site_is_rejected(
        string origin, string? secFetchSite, HttpStatusCode expected)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/refresh");
        request.Headers.Add("Origin", origin);
        if (secFetchSite is not null)
        {
            request.Headers.Add("Sec-Fetch-Site", secFetchSite);
        }

        using var response = await client.SendAsync(request, _ct);

        response.StatusCode.ShouldBe(expected); // 401 = qua bộ lọc Origin, handler từ chối vì không có cookie
    }

    [Fact]
    public async Task Unhandled_exception_in_production_returns_generic_500_problem()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(ProbeEndpoints.Unhandled, _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        var body = await response.Content.ReadAsStringAsync(_ct);
        body.ShouldNotContain("hunter2");
        body.ShouldNotContain(nameof(InvalidOperationException));
        body.ShouldNotContain(" at ", Case.Sensitive); // không có dòng stack trace
        body.ShouldContain("traceId");
    }
}

/// <summary>Khoá ký JWT ngắn hơn 32 ký tự (256 bit) → app dừng lúc khởi động (không ký token bằng khoá yếu).</summary>
public sealed class JwtSigningKeyStrengthTests
{
    [Fact]
    public async Task App_refuses_to_start_with_a_signing_key_shorter_than_32_characters()
    {
        await using var app = StandaloneApp.Build(new Dictionary<string, string?> { ["Jwt:SigningKey"] = new string('k', 31) });

        var exception = await Should.ThrowAsync<OptionsValidationException>(() => app.StartAsync(TestContext.Current.CancellationToken));

        exception.Message.ShouldContain("SigningKey");
    }
}

/// <summary>
/// Khoá ký mẫu công khai (mặc định của compose, <c>DEV-ONLY-…</c>) ngoài Development → Warning lúc khởi động, không log khoá.
/// </summary>
public sealed class SampleSigningKeyCheckTests
{
    private const string _composeDefaultPattern = @"JWT_SIGNING_KEY:-(?<key>[^}]+)\}";

    [Theory]
    [InlineData("DEV-ONLY-jwt-signing-key-minishop-local-not-a-secret-0123456789")] // appsettings.Development.json
    [InlineData("a-random-but-change-me-placeholder-key-000000000")]
    public async Task Sample_key_outside_development_logs_a_warning_without_the_key(string key)
    {
        var logger = new ListLogger<SampleSigningKeyCheck>();

        await RunAsync(Environments.Production, key, logger);

        var entry = logger.Entries.ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Warning);
        entry.Message.ShouldContain("Jwt__SigningKey");
        entry.Message.ShouldNotContain(key);
    }

    [Fact]
    public async Task Sample_key_in_development_or_random_key_in_production_logs_nothing()
    {
        var logger = new ListLogger<SampleSigningKeyCheck>();

        await RunAsync(Environments.Development, "DEV-ONLY-jwt-signing-key-minishop-local-not-a-secret-0123456789", logger);
        await RunAsync(Environments.Production, ApiFactory.TestSigningKey, logger);

        logger.Entries.ShouldBeEmpty();
    }

    [Fact]
    public void Compose_default_signing_key_is_recognised_as_a_sample()
    {
        var compose = Path.Combine(FindRepoRoot(), "compose.yaml");
        var match = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(compose), _composeDefaultPattern);

        match.Success.ShouldBeTrue("compose.yaml không còn mặc định JWT_SIGNING_KEY:-… (cập nhật test này).");
        SampleSigningKeyCheck.IsSampleKey(match.Groups["key"].Value.Trim()).ShouldBeTrue();
    }

    private static Task RunAsync(string environment, string key, ILogger<SampleSigningKeyCheck> logger) =>
        new SampleSigningKeyCheck(
                new HostingEnvironment { EnvironmentName = environment },
                Options.Create(new JwtOptions { Issuer = "i", Audience = "a", SigningKey = key }),
                logger)
            .StartAsync(TestContext.Current.CancellationToken);

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "compose.yaml")))
            {
                return dir.FullName;
            }
        }

        throw new DirectoryNotFoundException("Không tìm thấy compose.yaml phía trên thư mục chạy test.");
    }

    private sealed class ListLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }
}
