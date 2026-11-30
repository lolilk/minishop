using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using MiniShop.Api.IntegrationTests.Persistence;
using Testcontainers.PostgreSql;
using Testcontainers.Redis;

namespace MiniShop.Api.IntegrationTests.Api;

/// <summary>PostgreSQL + Redis thật (Testcontainers, cùng image với compose) cho health check.</summary>
public sealed class HealthFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17.12-alpine").Build();
    private readonly RedisContainer _redis = new RedisBuilder("redis:7.2.17-alpine").Build();

    public string PostgresConnectionString => _postgres.GetConnectionString();

    public string RedisConnectionString => _redis.GetConnectionString();

    public async ValueTask InitializeAsync() =>
        await Task.WhenAll(_postgres.StartAndWaitUntilReachableAsync(), _redis.StartAndWaitUntilReachableAsync());

    public async ValueTask DisposeAsync()
    {
        await _redis.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}

/// <summary>Host thật trỏ tới Postgres/Redis cho trước (không migrate: health check chỉ cần kết nối được).</summary>
public sealed class HealthApiFactory(string postgres, string redis) : ApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("ConnectionStrings:Postgres", postgres);
        builder.UseSetting("ConnectionStrings:Redis", redis);
    }
}

/// <summary>
/// T6.1: <c>/health</c> và <c>/health/ready</c> kiểm PostgreSQL + Redis (200 Healthy / 503 Unhealthy);
/// <c>/health/live</c> không kiểm dependency (healthcheck container). Body không lộ chi tiết lỗi.
/// </summary>
public sealed class HealthCheckTests(HealthFixture fixture) : IClassFixture<HealthFixture>
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/health")]
    [InlineData("/health/ready")]
    public async Task Healthy_when_postgres_and_redis_are_up(string path)
    {
        await using var factory = new HealthApiFactory(fixture.PostgresConnectionString, fixture.RedisConnectionString);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(path, _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/json");
        var body = await ReadJsonAsync(response);
        body.GetProperty("status").GetString().ShouldBe("Healthy");
        Checks(body).ShouldBe(new Dictionary<string, string> { ["postgres"] = "Healthy", ["redis"] = "Healthy" });
    }

    [Fact]
    public async Task Unhealthy_503_when_redis_is_stopped_and_live_stays_200()
    {
        // Redis riêng cho test này để dừng được mà không ảnh hưởng test khác.
        await using var redis = new RedisBuilder("redis:7.2.17-alpine").Build();
        await redis.StartAndWaitUntilReachableAsync();
        await using var factory = new HealthApiFactory(fixture.PostgresConnectionString, redis.GetConnectionString());
        using var client = factory.CreateClient();

        using (var before = await client.GetAsync("/health", _ct))
        {
            before.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        await redis.StopAsync(_ct);

        using var response = await client.GetAsync("/health", _ct);
        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        var body = await ReadJsonAsync(response);
        body.GetProperty("status").GetString().ShouldBe("Unhealthy");
        Checks(body).ShouldBe(new Dictionary<string, string> { ["postgres"] = "Healthy", ["redis"] = "Unhealthy" });

        using var live = await client.GetAsync("/health/live", _ct);
        live.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ReadJsonAsync(live)).GetProperty("status").GetString().ShouldBe("Healthy");
    }

    [Fact]
    public async Task Unhealthy_503_when_redis_connection_string_points_nowhere()
    {
        await using var factory = new HealthApiFactory(fixture.PostgresConnectionString, "127.0.0.1:1,connectTimeout=1000");
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/health/ready", _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        Checks(await ReadJsonAsync(response))["redis"].ShouldBe("Unhealthy");
    }

    [Fact]
    public async Task Unhealthy_503_when_postgres_is_unreachable_without_leaking_details()
    {
        const string postgres = "Host=127.0.0.1;Port=1;Database=minishop;Username=u;Password=secret-never-shown;Timeout=2";
        await using var factory = new HealthApiFactory(postgres, fixture.RedisConnectionString);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/health", _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        var raw = await response.Content.ReadAsStringAsync(_ct);
        raw.ShouldNotContain("secret-never-shown");
        raw.ShouldNotContain("127.0.0.1");
        var body = JsonDocument.Parse(raw).RootElement;
        Checks(body).ShouldBe(new Dictionary<string, string> { ["postgres"] = "Unhealthy", ["redis"] = "Healthy" });
    }

    [Fact]
    public async Task Live_is_healthy_even_without_any_dependency()
    {
        // ApiFactory mặc định: Postgres "unused", Redis không cấu hình.
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        using var live = await client.GetAsync("/health/live", _ct);
        using var ready = await client.GetAsync("/health/ready", _ct);

        live.StatusCode.ShouldBe(HttpStatusCode.OK);
        Checks(await ReadJsonAsync(live)).ShouldBeEmpty();
        ready.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        Checks(await ReadJsonAsync(ready))["redis"].ShouldBe("Unhealthy");
    }

    [Fact]
    public async Task Health_endpoints_are_anonymous_and_carry_a_correlation_id()
    {
        await using var factory = new HealthApiFactory(fixture.PostgresConnectionString, fixture.RedisConnectionString);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/health", _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);   // không token vẫn 200 (không 401)
        Guid.TryParse(response.Headers.GetValues("X-Correlation-Id").Single(), out _).ShouldBeTrue();
    }

    private static Dictionary<string, string> Checks(JsonElement body) =>
        body.GetProperty("checks").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);

    private async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync(_ct)).RootElement;
}
