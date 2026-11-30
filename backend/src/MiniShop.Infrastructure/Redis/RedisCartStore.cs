using Microsoft.Extensions.Options;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;
using MiniShop.Application.Features.ShoppingCart;
using StackExchange.Redis;

namespace MiniShop.Infrastructure.Redis;

/// <summary>
/// Giỏ hàng trong Redis: mỗi người dùng một HASH tại khoá <c>minishop:cart:{userId}</c>, field = productId, value =
/// số lượng. Khoá có TTL (<see cref="CartOptions.Ttl"/>), gia hạn ở mỗi lần ghi.
/// </summary>
/// <remarks>
/// Ghi có điều kiện (giới hạn dòng/số lượng, "chỉ sửa dòng đã có") chạy bằng script Lua: Redis thực thi cả script như MỘT
/// lệnh, không lệnh nào của client khác chen vào giữa → hai request "thêm" cùng lúc không mất số lượng của nhau và không
/// cùng lọt qua giới hạn. Lỗi kết nối/timeout của Redis → <see cref="ServiceUnavailableException"/> (503).
/// </remarks>
internal sealed class RedisCartStore(RedisConnection redis, IOptions<CartOptions> options) : ICartStore
{
    public const string KeyPrefix = "minishop:cart:";

    /// <summary>Khoá "đang đặt hàng" — tiền tố khác giỏ để quét <c>minishop:cart:*</c> chỉ thấy giỏ.</summary>
    public const string CheckoutLockPrefix = "minishop:checkout-lock:";

    private const int _added = 1;
    private const int _lineLimitReached = -1;
    private const int _quantityLimitExceeded = -2;

    // KEYS[1] = khoá giỏ; ARGV = productId, số lượng cộng thêm, tối đa/dòng, tối đa số dòng, TTL (giây).
    // Trả {mã kết quả, số lượng của dòng sau thao tác}. HGET trả false khi chưa có field.
    private const string _addScript = """
        local current = tonumber(redis.call('HGET', KEYS[1], ARGV[1]) or '0')
        if current == 0 and redis.call('HLEN', KEYS[1]) >= tonumber(ARGV[4]) then
          return {-1, 0}
        end
        local next = current + tonumber(ARGV[2])
        if next > tonumber(ARGV[3]) then
          return {-2, current}
        end
        redis.call('HSET', KEYS[1], ARGV[1], next)
        redis.call('EXPIRE', KEYS[1], ARGV[5])
        return {1, next}
        """;

    // Chỉ sửa dòng đã có (không cho PUT "lách" bước kiểm sản phẩm còn bán của Add). Trả 1 nếu đã ghi, 0 nếu không có dòng.
    private const string _updateScript = """
        if redis.call('HEXISTS', KEYS[1], ARGV[1]) == 0 then
          return 0
        end
        redis.call('HSET', KEYS[1], ARGV[1], ARGV[2])
        redis.call('EXPIRE', KEYS[1], ARGV[3])
        return 1
        """;

    // Trừ phần đã đặt khỏi giỏ. ARGV[1] = TTL (giây); tiếp theo là từng cặp (productId, số lượng đã đặt). Dòng không có
    // trong ARGV (thêm sau lúc đọc giỏ) không bị đụng tới. HDEL field cuối cùng thì Redis tự xoá khoá → EXPIRE chỉ khi còn.
    private const string _removeOrderedScript = """
        for i = 2, #ARGV, 2 do
          local current = tonumber(redis.call('HGET', KEYS[1], ARGV[i]) or '0')
          local ordered = tonumber(ARGV[i + 1])
          if current > ordered then
            redis.call('HINCRBY', KEYS[1], ARGV[i], -ordered)
          elseif current > 0 then
            redis.call('HDEL', KEYS[1], ARGV[i])
          end
        end
        if redis.call('EXISTS', KEYS[1]) == 1 then
          redis.call('EXPIRE', KEYS[1], ARGV[1])
        end
        return 1
        """;

    // Mở khoá có điều kiện: chỉ DEL khi value vẫn là token của mình (khoá đã hết hạn và bị request khác lấy thì không
    // xoá nhầm khoá của họ).
    private const string _unlockScript = """
        if redis.call('GET', KEYS[1]) == ARGV[1] then
          return redis.call('DEL', KEYS[1])
        end
        return 0
        """;

    public static RedisKey Key(Guid userId) => KeyPrefix + userId.ToString("D");

    public static RedisKey CheckoutLockKey(Guid userId) => CheckoutLockPrefix + userId.ToString("D");

    public Task<Cart> GetAsync(Guid userId, CancellationToken cancellationToken) => RunAsync(async db =>
    {
        var entries = await db.HashGetAllAsync(Key(userId));
        var lines = new List<CartLine>(entries.Length);
        foreach (var entry in entries)
        {
            // Bỏ qua dữ liệu lạ (không phải do app ghi) thay vì làm hỏng cả giỏ.
            if (Guid.TryParse(entry.Name.ToString(), out var productId) && entry.Value.TryParse(out int quantity) && quantity > 0)
            {
                lines.Add(new CartLine(productId, quantity));
            }
        }

        return lines.Count == 0 ? Cart.Empty : new Cart(lines);
    }, cancellationToken);

    public Task<CartAddResult> AddAsync(
        Guid userId,
        Guid productId,
        int quantity,
        CartLimits limits,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);

        return RunAsync(async db =>
        {
            var result = await db.ScriptEvaluateAsync(
                _addScript,
                [Key(userId)],
                [Field(productId), quantity, limits.MaxQuantityPerLine, limits.MaxLines, TtlSeconds]);
            var values = (RedisResult[])result!;
            var lineQuantity = (int)values[1];
            return (int)values[0] switch
            {
                _added => new CartAddResult(CartAddOutcome.Added, lineQuantity),
                _lineLimitReached => new CartAddResult(CartAddOutcome.LineLimitReached, lineQuantity),
                _quantityLimitExceeded => new CartAddResult(CartAddOutcome.QuantityLimitExceeded, lineQuantity),
                var code => throw new InvalidOperationException($"Unexpected cart script result {code}."),
            };
        }, cancellationToken);
    }

    public Task<bool> UpdateQuantityAsync(Guid userId, Guid productId, int quantity, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);

        return RunAsync(async db =>
        {
            var result = await db.ScriptEvaluateAsync(_updateScript, [Key(userId)], [Field(productId), quantity, TtlSeconds]);
            return (int)result == 1;
        }, cancellationToken);
    }

    public Task RemoveAsync(Guid userId, Guid productId, CancellationToken cancellationToken) => RunAsync(async db =>
    {
        // MULTI/EXEC: xoá field + gia hạn cùng lúc. Hash hết field thì Redis tự xoá khoá (EXPIRE lên khoá không có là no-op).
        var transaction = db.CreateTransaction();
        _ = transaction.HashDeleteAsync(Key(userId), Field(productId));
        _ = transaction.KeyExpireAsync(Key(userId), Ttl);
        await transaction.ExecuteAsync();
        return true;
    }, cancellationToken);

    public Task ClearAsync(Guid userId, CancellationToken cancellationToken) =>
        RunAsync(db => db.KeyDeleteAsync(Key(userId)), cancellationToken);

    public Task RemoveOrderedAsync(
        Guid userId,
        IReadOnlyDictionary<Guid, int> orderedQuantities,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(orderedQuantities);
        if (orderedQuantities.Count == 0)
        {
            return Task.CompletedTask;
        }

        var args = new RedisValue[1 + (orderedQuantities.Count * 2)];
        args[0] = TtlSeconds;
        var i = 1;
        foreach (var (productId, quantity) in orderedQuantities)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity, nameof(orderedQuantities));
            args[i++] = Field(productId);
            args[i++] = quantity;
        }

        return RunAsync(db => db.ScriptEvaluateAsync(_removeOrderedScript, [Key(userId)], args), cancellationToken);
    }

    public Task<string?> TryLockCheckoutAsync(Guid userId, TimeSpan duration, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration, TimeSpan.Zero);

        return RunAsync<string?>(async db =>
        {
            var token = Guid.NewGuid().ToString("N");
            // SET key token NX PX duration: một lệnh, nguyên tử.
            return await db.StringSetAsync(CheckoutLockKey(userId), token, duration, When.NotExists) ? token : null;
        }, cancellationToken);
    }

    public Task UnlockCheckoutAsync(Guid userId, string lockToken, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(lockToken);

        return RunAsync(
            db => db.ScriptEvaluateAsync(_unlockScript, [CheckoutLockKey(userId)], [lockToken]),
            cancellationToken);
    }

    private TimeSpan Ttl => options.Value.Ttl;

    private long TtlSeconds => (long)Math.Ceiling(Ttl.TotalSeconds);

    private static RedisValue Field(Guid productId) => productId.ToString("D");

    /// <summary>
    /// StackExchange.Redis không nhận <see cref="CancellationToken"/>: kiểm trước khi gửi lệnh. Lệnh đã gửi thì để chạy
    /// xong (huỷ giữa chừng không làm Redis dừng lệnh, chỉ làm client không biết kết quả).
    /// </summary>
    private async Task<T> RunAsync<T>(Func<IDatabase, Task<T>> operation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            return await operation(await redis.GetDatabaseAsync());
        }
        catch (Exception ex) when (ex is RedisConnectionException or RedisTimeoutException)
        {
            throw new ServiceUnavailableException(CartErrors.UnavailableCode, CartErrors.UnavailableMessage, ex);
        }
    }
}
