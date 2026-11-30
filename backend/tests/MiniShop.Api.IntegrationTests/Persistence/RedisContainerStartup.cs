using StackExchange.Redis;
using Testcontainers.Redis;

namespace MiniShop.Api.IntegrationTests.Persistence;

/// <summary>
/// Khởi động container Redis rồi chờ tới khi <c>PING</c> từ PHÍA TEST thành công — cùng lý do với
/// <see cref="PostgresContainerStartup"/>: wait strategy mặc định chạy <c>redis-cli ping</c> bên trong container, còn
/// cổng forward của Colima ra host có thể chưa thông. Giỏ hàng lưu trong Redis (không phải cache) nên lệnh đầu hỏng là
/// test đỏ (503), không được "coi như miss".
/// </summary>
internal static class RedisContainerStartup
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan _delay = TimeSpan.FromMilliseconds(250);

    public static async Task StartAndWaitUntilReachableAsync(this RedisContainer container)
    {
        await container.StartAsync();

        var options = ConfigurationOptions.Parse(container.GetConnectionString());
        options.AbortOnConnectFail = true;
        options.ConnectTimeout = 2_000;
        var deadline = DateTime.UtcNow + _timeout;
        while (true)
        {
            try
            {
                await using var connection = await ConnectionMultiplexer.ConnectAsync(options);
                await connection.GetDatabase().PingAsync();
                return;
            }
            catch (Exception ex) when ((ex is RedisException or RedisTimeoutException) && DateTime.UtcNow < deadline)
            {
                await Task.Delay(_delay);
            }
        }
    }
}
