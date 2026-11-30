using MiniShop.Api.IntegrationTests.Catalog;
using MiniShop.Application.Abstractions;
using MiniShop.Infrastructure.Redis;
using StackExchange.Redis;

namespace MiniShop.Api.IntegrationTests.Auth;

/// <summary>
/// <see cref="RedisPendingRegistrationStore"/> trên Redis thật (Testcontainers): TTL đúng lúc mã hết hạn (đăng ký bỏ dở tự
/// biến mất), ghi đè đặt lại số lần sai, tăng/giành không tạo lại khoá đã hết hạn, giành chỉ thắng với đúng mã.
/// </summary>
public sealed class RedisPendingRegistrationStoreTests(CatalogCacheFixture fixture) : IClassFixture<CatalogCacheFixture>, IAsyncDisposable
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private readonly RedisConnection _connection = new(fixture.RedisConnectionString);

    private RedisPendingRegistrationStore Store => new(_connection);

    [Fact]
    public async Task Save_then_get_round_trips_and_key_expires_at_code_expiry()
    {
        var pending = NewPending(TimeSpan.FromMinutes(10));

        await Store.SaveAsync(pending, _ct);

        var read = (await Store.GetAsync(pending.Email, _ct)).ShouldNotBeNull();
        read.ShouldBe(pending with
        {
            // Lưu theo mili giây Unix.
            ExpiresAt = DateTimeOffset.FromUnixTimeMilliseconds(pending.ExpiresAt.ToUnixTimeMilliseconds()),
            ResendAvailableAt = DateTimeOffset.FromUnixTimeMilliseconds(pending.ResendAvailableAt.ToUnixTimeMilliseconds()),
        });
        await using var redis = await ConnectionMultiplexer.ConnectAsync(fixture.RedisConnectionString);
        var ttl = (await redis.GetDatabase().KeyTimeToLiveAsync(RedisPendingRegistrationStore.Key(pending.Email)))!.Value;
        ttl.ShouldBeInRange(TimeSpan.FromMinutes(9), TimeSpan.FromMinutes(10));
    }

    [Fact]
    public async Task Key_disappears_by_itself_when_expired()
    {
        var pending = NewPending(TimeSpan.FromSeconds(1));
        await Store.SaveAsync(pending, _ct);

        await Task.Delay(TimeSpan.FromMilliseconds(1500), _ct);

        (await Store.GetAsync(pending.Email, _ct)).ShouldBeNull();
        (await Store.IncrementFailedAttemptsAsync(pending.Email, _ct)).ShouldBeNull();
        await using var redis = await ConnectionMultiplexer.ConnectAsync(fixture.RedisConnectionString);
        (await redis.GetDatabase().KeyExistsAsync(RedisPendingRegistrationStore.Key(pending.Email))).ShouldBeFalse();
    }

    [Fact]
    public async Task Increment_counts_and_save_overwrites_resetting_attempts()
    {
        var pending = NewPending(TimeSpan.FromMinutes(10));
        await Store.SaveAsync(pending, _ct);

        (await Store.IncrementFailedAttemptsAsync(pending.Email, _ct)).ShouldBe(1);
        (await Store.IncrementFailedAttemptsAsync(pending.Email, _ct)).ShouldBe(2);
        (await Store.GetAsync(pending.Email, _ct))!.FailedAttempts.ShouldBe(2);

        await Store.SaveAsync(pending with { CodeHash = "new:hash", FailedAttempts = 0 }, _ct);

        var read = (await Store.GetAsync(pending.Email, _ct))!;
        read.FailedAttempts.ShouldBe(0);
        read.CodeHash.ShouldBe("new:hash");
    }

    [Fact]
    public async Task Increment_on_missing_key_does_not_create_a_key_without_ttl()
    {
        var email = $"missing-{Guid.NewGuid():N}@test.local";

        (await Store.IncrementFailedAttemptsAsync(email, _ct)).ShouldBeNull();

        await using var redis = await ConnectionMultiplexer.ConnectAsync(fixture.RedisConnectionString);
        (await redis.GetDatabase().KeyExistsAsync(RedisPendingRegistrationStore.Key(email))).ShouldBeFalse();
    }

    [Fact]
    public async Task Consume_succeeds_once_and_only_with_the_current_code_hash()
    {
        var pending = NewPending(TimeSpan.FromMinutes(10));
        await Store.SaveAsync(pending, _ct);

        (await Store.TryConsumeAsync(pending.Email, "other:hash", _ct)).ShouldBeFalse();
        (await Store.GetAsync(pending.Email, _ct)).ShouldNotBeNull();

        var results = await Task.WhenAll(
            Store.TryConsumeAsync(pending.Email, pending.CodeHash, _ct),
            Store.TryConsumeAsync(pending.Email, pending.CodeHash, _ct));

        results.Count(won => won).ShouldBe(1);
        (await Store.GetAsync(pending.Email, _ct)).ShouldBeNull();
    }

    public async ValueTask DisposeAsync() => await _connection.DisposeAsync();

    private static PendingRegistration NewPending(TimeSpan lifetime)
    {
        var now = DateTimeOffset.UtcNow;
        return new PendingRegistration(
            $"store-{Guid.NewGuid():N}@test.local",
            "Khách Redis",
            "AQAAAAIAAYagAAAAE-fake-hash",
            "00112233445566778899AABBCCDDEEFF:ABCDEF",
            now + lifetime,
            now + TimeSpan.FromSeconds(60));
    }
}
