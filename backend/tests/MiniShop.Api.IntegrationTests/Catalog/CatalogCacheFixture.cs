using Microsoft.AspNetCore.Hosting;
using MiniShop.Api.IntegrationTests.Api;
using MiniShop.Api.IntegrationTests.Persistence;
using Testcontainers.PostgreSql;
using Testcontainers.Redis;

namespace MiniShop.Api.IntegrationTests.Catalog;

/// <summary>
/// PostgreSQL + Redis thật (Testcontainers, cùng image với compose) cho test HybridCache và giỏ hàng Redis (T4.1).
/// <see cref="Api"/> là instance API chính; <see cref="CreateInstance"/> dựng thêm instance dùng CHUNG DB và Redis (L1 riêng) để chứng minh L2.
/// </summary>
public sealed class CatalogCacheFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17.12-alpine").Build();
    private readonly RedisContainer _redis = new RedisBuilder("redis:7.2.17-alpine").Build();
    private readonly List<CachingApiFactory> _instances = [];

    public CachingApiFactory Api { get; private set; } = default!;

    public string RedisConnectionString => _redis.GetConnectionString();

    public string PostgresConnectionString => _postgres.GetConnectionString();

    /// <summary>
    /// Tắt output cache (N10) của một instance: test đo riêng lớp HybridCache (T3.2) — vd. "tổ hợp không cache thì đọc
    /// thẳng DB" — cần request tới được endpoint, không bị output cache phía trước trả bản đã lưu.
    /// </summary>
    public static IReadOnlyDictionary<string, string> OutputCacheDisabled { get; } =
        new Dictionary<string, string> { ["Caching:Output:Enabled"] = "false" };

    /// <summary>
    /// Instance API mới (L1 rỗng). <paramref name="redis"/> ghi đè connection string Redis (vd. Redis không tới được);
    /// <paramref name="settings"/> ghi đè cấu hình khác (vd. <c>Caching:Catalog:DetailExpiration</c>).
    /// </summary>
    public CachingApiFactory CreateInstance(string? redis = null, IReadOnlyDictionary<string, string>? settings = null)
    {
        var instance = new CachingApiFactory(_postgres.GetConnectionString(), redis ?? _redis.GetConnectionString(), settings);
        _instances.Add(instance);
        return instance;
    }

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAndWaitUntilReachableAsync(), _redis.StartAndWaitUntilReachableAsync());
        Api = CreateInstance();
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var instance in _instances)
        {
            await instance.DisposeAsync();
        }

        await _redis.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}

/// <summary>Host thật với connection string Postgres/Redis cho trước; migrate + seed lúc khởi động (idempotent).</summary>
public sealed class CachingApiFactory(string postgres, string redis, IReadOnlyDictionary<string, string>? settings = null)
    : ApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("ConnectionStrings:Postgres", postgres);
        builder.UseSetting("ConnectionStrings:Redis", redis);
        builder.UseSetting("Database:MigrateOnStartup", "true");
        foreach (var (key, value) in settings ?? new Dictionary<string, string>())
        {
            builder.UseSetting(key, value);
        }
    }
}
