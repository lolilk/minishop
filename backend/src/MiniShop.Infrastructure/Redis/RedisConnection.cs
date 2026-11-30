using StackExchange.Redis;

namespace MiniShop.Infrastructure.Redis;

/// <summary>
/// MỘT <see cref="IConnectionMultiplexer"/> cho dữ liệu Redis của app (giỏ hàng), singleton, mở lười ở lần dùng đầu.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Mở lười: host vẫn khởi động khi chưa có Redis; test host không cấu hình Redis vẫn chạy (chỉ endpoint giỏ lỗi).</item>
/// <item><c>ConnectAsync</c> được <c>await</c> trước lệnh đầu tiên → lệnh đầu không gặp "chưa kết nối" (FailFast).</item>
/// <item>Cùng cấu hình với L2 của HybridCache (<see cref="DependencyInjection.CreateRedisCacheConfiguration"/>):
/// <c>AbortOnConnectFail = false</c> (Redis chưa lên lúc mở thì vẫn trả multiplexer, tự nối lại nền) +
/// <c>BacklogPolicy.FailFast</c> (mất kết nối → lệnh lỗi NGAY, request nhận 503 thay vì treo tới timeout).</item>
/// <item>Không dùng chung multiplexer với <c>RedisCache</c> của HybridCache: hai kết nối nhỏ, nhưng giỏ không phụ thuộc
/// cách <c>RedisCache</c> tự xử lý/dispose kết nối của nó.</item>
/// </list>
/// </remarks>
internal sealed class RedisConnection(string? connectionString) : IAsyncDisposable, IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ConnectionMultiplexer? _multiplexer;

    public async Task<IDatabase> GetDatabaseAsync()
    {
        if (_multiplexer is { } ready)
        {
            return ready.GetDatabase();
        }

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("Thiếu 'ConnectionStrings:Redis': giỏ hàng lưu trong Redis nên bắt buộc cấu hình.");
        }

        await _gate.WaitAsync();
        try
        {
            _multiplexer ??= await ConnectionMultiplexer.ConnectAsync(
                DependencyInjection.CreateRedisCacheConfiguration(connectionString));
            return _multiplexer.GetDatabase();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_multiplexer is { } multiplexer)
        {
            await multiplexer.DisposeAsync();
        }

        _gate.Dispose();
    }

    public void Dispose()
    {
        _multiplexer?.Dispose();
        _gate.Dispose();
    }
}
