using System.Globalization;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;
using StackExchange.Redis;

namespace MiniShop.Infrastructure.Redis;

/// <summary>
/// Đăng ký chờ xác thực email trong Redis: một HASH tại <c>minishop:pending-registration:{email}</c>, hết hạn đúng lúc
/// mã hết hạn (<c>PEXPIREAT</c>) → đăng ký bỏ dở tự biến mất, không cần job dọn. Đếm sai và "giành" đăng ký chạy bằng
/// Lua (một lệnh nguyên tử), không tạo lại khoá đã hết hạn.
/// </summary>
internal sealed class RedisPendingRegistrationStore(RedisConnection redis) : IPendingRegistrationStore
{
    public const string KeyPrefix = "minishop:pending-registration:";
    public const string UnavailableCode = "registration.unavailable";
    public const string UnavailableMessage = "Hệ thống đăng ký tạm thời gián đoạn, vui lòng thử lại sau.";

    private const string _fullName = "fullName";
    private const string _passwordHash = "passwordHash";
    private const string _codeHash = "codeHash";
    private const string _expiresAt = "expiresAt";
    private const string _resendAt = "resendAt";
    private const string _attempts = "attempts";

    // Chỉ tăng khi khoá còn (HINCRBY lên khoá đã hết hạn sẽ tạo khoá mới KHÔNG có TTL).
    private const string _incrementScript = """
        if redis.call('EXISTS', KEYS[1]) == 0 then
          return -1
        end
        return redis.call('HINCRBY', KEYS[1], 'attempts', 1)
        """;

    // Xoá chỉ khi mã vẫn là mã đã kiểm (đăng ký lại/gửi lại giữa chừng đã thay mã thì không xoá nhầm bản mới).
    private const string _consumeScript = """
        if redis.call('HGET', KEYS[1], 'codeHash') == ARGV[1] then
          return redis.call('DEL', KEYS[1])
        end
        return 0
        """;

    public static RedisKey Key(string email) => KeyPrefix + email;

    public Task SaveAsync(PendingRegistration registration, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(registration);

        return RunAsync(async db =>
        {
            var key = Key(registration.Email);
            // MULTI/EXEC: xoá bản cũ (kể cả số lần sai) + ghi bản mới + đặt hạn cùng lúc.
            var transaction = db.CreateTransaction();
            _ = transaction.KeyDeleteAsync(key);
            _ = transaction.HashSetAsync(key,
            [
                new HashEntry(_fullName, registration.FullName),
                new HashEntry(_passwordHash, registration.PasswordHash),
                new HashEntry(_codeHash, registration.CodeHash),
                new HashEntry(_expiresAt, registration.ExpiresAt.ToUnixTimeMilliseconds()),
                new HashEntry(_resendAt, registration.ResendAvailableAt.ToUnixTimeMilliseconds()),
                new HashEntry(_attempts, registration.FailedAttempts),
            ]);
            _ = transaction.KeyExpireAsync(key, registration.ExpiresAt.UtcDateTime);
            await transaction.ExecuteAsync();
            return true;
        }, cancellationToken);
    }

    public Task<PendingRegistration?> GetAsync(string email, CancellationToken cancellationToken) => RunAsync(async db =>
    {
        var entries = (await db.HashGetAllAsync(Key(email))).ToDictionary(e => e.Name.ToString(), e => e.Value);
        if (!entries.TryGetValue(_fullName, out var fullName)
            || !entries.TryGetValue(_passwordHash, out var passwordHash)
            || !entries.TryGetValue(_codeHash, out var codeHash)
            || !TryReadTime(entries, _expiresAt, out var expiresAt)
            || !TryReadTime(entries, _resendAt, out var resendAt)
            || !entries.TryGetValue(_attempts, out var attemptsValue)
            || !attemptsValue.TryParse(out int attempts))
        {
            return null; // không có, hoặc dữ liệu lạ không do app ghi → coi như không có
        }

        return new PendingRegistration(email, fullName!, passwordHash!, codeHash!, expiresAt, resendAt, attempts);
    }, cancellationToken);

    public Task<int?> IncrementFailedAttemptsAsync(string email, CancellationToken cancellationToken) => RunAsync<int?>(async db =>
    {
        var result = (int)await db.ScriptEvaluateAsync(_incrementScript, [Key(email)]);
        return result < 0 ? null : result;
    }, cancellationToken);

    public Task<bool> TryConsumeAsync(string email, string codeHash, CancellationToken cancellationToken) => RunAsync(async db =>
        (int)await db.ScriptEvaluateAsync(_consumeScript, [Key(email)], [codeHash]) == 1, cancellationToken);

    public Task RemoveAsync(string email, CancellationToken cancellationToken) =>
        RunAsync(db => db.KeyDeleteAsync(Key(email)), cancellationToken);

    private static bool TryReadTime(Dictionary<string, RedisValue> entries, string field, out DateTimeOffset value)
    {
        value = default;
        if (!entries.TryGetValue(field, out var raw)
            || !long.TryParse(raw.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var milliseconds))
        {
            return false;
        }

        value = DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);
        return true;
    }

    /// <summary>Giống giỏ hàng: lỗi kết nối/timeout của Redis → 503, không lộ exception của StackExchange.Redis.</summary>
    private async Task<T> RunAsync<T>(Func<IDatabase, Task<T>> operation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            return await operation(await redis.GetDatabaseAsync());
        }
        catch (Exception ex) when (ex is RedisConnectionException or RedisTimeoutException)
        {
            throw new ServiceUnavailableException(UnavailableCode, UnavailableMessage, ex);
        }
    }
}
