using System.Net.Sockets;
using Npgsql;
using Testcontainers.PostgreSql;

namespace MiniShop.Api.IntegrationTests.Persistence;

/// <summary>
/// Khởi động container PostgreSQL rồi chờ tới khi kết nối THẬT từ phía test thành công.
/// Wait strategy mặc định chạy <c>pg_isready</c> bên trong container; với Colima, cổng forward ra host có thể nhận TCP
/// trước khi nối thông tới Postgres → lần kết nối đầu nhận rác ("Received unknown response for SSLRequest") và cả class
/// test đỏ (~1/10 lượt chạy, cổng G3). Thử lại tới khi <c>SELECT 1</c> chạy được.
/// </summary>
internal static class PostgresContainerStartup
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan _delay = TimeSpan.FromMilliseconds(250);

    public static async Task StartAndWaitUntilReachableAsync(this PostgreSqlContainer container)
    {
        await container.StartAsync();

        // Pooling=false: không để connection hỏng từ lần thử thất bại nằm lại trong pool cho app dùng.
        var connectionString = new NpgsqlConnectionStringBuilder(container.GetConnectionString()) { Pooling = false }
            .ConnectionString;
        var deadline = DateTime.UtcNow + _timeout;
        while (true)
        {
            try
            {
                await using var connection = new NpgsqlConnection(connectionString);
                await connection.OpenAsync();
                await using var command = new NpgsqlCommand("SELECT 1", connection);
                await command.ExecuteScalarAsync();
                return;
            }
            catch (Exception ex) when ((ex is NpgsqlException or SocketException or IOException) && DateTime.UtcNow < deadline)
            {
                await Task.Delay(_delay);
            }
        }
    }
}
