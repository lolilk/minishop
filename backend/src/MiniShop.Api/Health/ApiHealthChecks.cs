using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace MiniShop.Api.Health;

/// <summary>
/// Health check của API (T6.1):
/// <list type="bullet">
/// <item><c>/health/live</c> — tiến trình còn chạy và nhận request, KHÔNG kiểm dependency. Dùng cho healthcheck container
/// (Postgres/Redis chập chờn không làm orchestrator giết/restart api vô ích).</item>
/// <item><c>/health/ready</c> — kiểm PostgreSQL và Redis (tag <see cref="ReadyTag"/>): đủ điều kiện phục vụ nghiệp vụ.</item>
/// <item><c>/health</c> — giống <c>/health/ready</c> (tên quen thuộc để kiểm tay/demo, chờ trong CI).</item>
/// </list>
/// Healthy → 200, Unhealthy → 503. Body JSON chỉ có tên check và trạng thái — không có description/exception (có thể lộ
/// địa chỉ máy chủ, chuỗi kết nối). Chi tiết lỗi nằm trong log của HealthCheckService.
/// </summary>
internal static class ApiHealthChecks
{
    public const string LivePath = "/health/live";
    public const string ReadyPath = "/health/ready";
    public const string HealthPath = "/health";
    public const string ReadyTag = "ready";

    public const string PostgresCheck = "postgres";
    public const string RedisCheck = "redis";

    /// <summary>Mỗi check tối đa 3 giây: Redis/Postgres treo thì healthcheck vẫn trả lời kịp (Unhealthy) thay vì treo theo.</summary>
    private const int _timeoutMs = 3_000;

    private static readonly TimeSpan _timeout = TimeSpan.FromMilliseconds(_timeoutMs);

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public static IServiceCollection AddApiHealthChecks(this IServiceCollection services, IConfiguration configuration)
    {
        var postgres = configuration.GetConnectionString("Postgres")
            ?? throw new InvalidOperationException("Thiếu connection string 'ConnectionStrings:Postgres'.");
        var redis = configuration.GetConnectionString("Redis");

        var checks = services.AddHealthChecks()
            .AddNpgSql(postgres, name: PostgresCheck, tags: [ReadyTag], timeout: _timeout);

        // Redis là nơi lưu giỏ hàng (bắt buộc ở môi trường chạy thật). Thiếu cấu hình → Unhealthy rõ ràng, không ném lúc khởi động
        // (host test không cấu hình Redis vẫn chạy được).
        if (string.IsNullOrWhiteSpace(redis))
        {
            checks.AddCheck(
                RedisCheck,
                () => HealthCheckResult.Unhealthy("ConnectionStrings:Redis chưa cấu hình."),
                tags: [ReadyTag]);
        }
        else
        {
            // Check của thư viện tự mở kết nối riêng (không dùng chung multiplexer của giỏ) và PING không nhận
            // CancellationToken → giới hạn thời gian ngay trong chuỗi kết nối (mặc định 5 giây). Tuỳ chọn ghi sau thắng.
            var healthRedis = $"{redis},connectTimeout={_timeoutMs},asyncTimeout={_timeoutMs},syncTimeout={_timeoutMs}";
            checks.AddRedis(healthRedis, name: RedisCheck, tags: [ReadyTag], timeout: _timeout);
        }

        return services;
    }

    public static IEndpointRouteBuilder MapApiHealthChecks(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapHealthChecks(LivePath, Options(_ => false));
        endpoints.MapHealthChecks(ReadyPath, Options(check => check.Tags.Contains(ReadyTag)));
        endpoints.MapHealthChecks(HealthPath, Options(check => check.Tags.Contains(ReadyTag)));
        return endpoints;
    }

    /// <summary>Request tới health check (healthcheck định kỳ của container) — log request hạ xuống Debug khi thành công.</summary>
    public static bool IsHealthRequest(HttpContext context) =>
        context.Request.Path.StartsWithSegments(HealthPath, StringComparison.OrdinalIgnoreCase);

    private static HealthCheckOptions Options(Func<HealthCheckRegistration, bool> predicate) => new()
    {
        Predicate = predicate,
        // Mặc định Degraded → 200; ghi rõ cả bảng để không phụ thuộc mặc định.
        ResultStatusCodes =
        {
            [HealthStatus.Healthy] = StatusCodes.Status200OK,
            [HealthStatus.Degraded] = StatusCodes.Status200OK,
            [HealthStatus.Unhealthy] = StatusCodes.Status503ServiceUnavailable,
        },
        ResponseWriter = WriteResponseAsync,
    };

    private static Task WriteResponseAsync(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json; charset=utf-8";
        context.Response.Headers.CacheControl = "no-store";
        var body = new HealthResponse(
            report.Status.ToString(),
            report.Entries.ToDictionary(e => e.Key, e => e.Value.Status.ToString(), StringComparer.Ordinal));
        return JsonSerializer.SerializeAsync(context.Response.Body, body, _json, context.RequestAborted);
    }

    private sealed record HealthResponse(string Status, IReadOnlyDictionary<string, string> Checks);
}
