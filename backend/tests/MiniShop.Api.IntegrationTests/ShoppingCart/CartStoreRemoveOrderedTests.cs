using Microsoft.Extensions.DependencyInjection;
using MiniShop.Api.IntegrationTests.Catalog;
using MiniShop.Application.Abstractions;
using StackExchange.Redis;

namespace MiniShop.Api.IntegrationTests.ShoppingCart;

/// <summary>
/// <see cref="ICartStore.RemoveOrderedAsync"/> trên Redis thật (Testcontainers): sau khi đặt hàng chỉ trừ đúng phần đã
/// đặt, không xoá dòng do tab khác thêm/tăng giữa lúc đọc giỏ và lúc xoá (review cổng G4). Trạng thái HASH + TTL đọc
/// thẳng bằng StackExchange.Redis.
/// </summary>
public sealed class CartStoreRemoveOrderedTests(CatalogCacheFixture fixture) : IClassFixture<CatalogCacheFixture>
{
    private static readonly CartLimits _limits = new(MaxQuantityPerLine: 99, MaxLines: 50);

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private ICartStore Store => fixture.Api.Services.GetRequiredService<ICartStore>();

    [Fact]
    public async Task Removes_only_the_ordered_part_and_keeps_lines_outside_the_snapshot_with_renewed_ttl()
    {
        var userId = Guid.CreateVersion7();
        var (equal, increased, decreased, added) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await AddAsync(userId, equal, 2);
        await AddAsync(userId, increased, 1);
        await AddAsync(userId, decreased, 3);
        var snapshot = new Dictionary<Guid, int> { [equal] = 2, [increased] = 1, [decreased] = 3 };

        // "Tab khác" giữa lúc đọc giỏ và lúc xoá: tăng một dòng, giảm một dòng, thêm sản phẩm mới.
        await AddAsync(userId, increased, 4);                                  // 1 → 5
        (await Store.UpdateQuantityAsync(userId, decreased, 1, _ct)).ShouldBeTrue(); // 3 → 1
        await AddAsync(userId, added, 2);
        await using var redis = await ConnectionMultiplexer.ConnectAsync(fixture.RedisConnectionString);
        var db = redis.GetDatabase();
        var key = $"minishop:cart:{userId}";
        await db.KeyExpireAsync(key, TimeSpan.FromMinutes(1)); // giả lập giỏ sắp hết hạn

        await Store.RemoveOrderedAsync(userId, snapshot, _ct);

        (await HashAsync(db, key)).ShouldBe(
            new Dictionary<string, string>
            {
                [increased.ToString()] = "4", // phần dư 5 − 1
                [added.ToString()] = "2",     // ngoài snapshot: giữ nguyên
            },
            ignoreOrder: true);
        (await db.KeyTimeToLiveAsync(key))!.Value.ShouldBeGreaterThan(TimeSpan.FromDays(6));
        (await Store.GetAsync(userId, _ct)).Items.ShouldBe(
            [new CartLine(increased, 4), new CartLine(added, 2)], ignoreOrder: true);
    }

    [Fact]
    public async Task Removing_every_ordered_line_deletes_the_key()
    {
        var userId = Guid.CreateVersion7();
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        await AddAsync(userId, first, 2);
        await AddAsync(userId, second, 1);

        await Store.RemoveOrderedAsync(userId, new Dictionary<Guid, int> { [first] = 2, [second] = 1 }, _ct);

        await using var redis = await ConnectionMultiplexer.ConnectAsync(fixture.RedisConnectionString);
        (await redis.GetDatabase().KeyExistsAsync($"minishop:cart:{userId}")).ShouldBeFalse();
        (await Store.GetAsync(userId, _ct)).Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task Missing_cart_or_line_removed_meanwhile_is_a_no_op_and_creates_no_key()
    {
        var userId = Guid.CreateVersion7();
        var kept = Guid.NewGuid();
        await AddAsync(userId, kept, 1);

        // Dòng đã bị tab khác bỏ (không còn trong hash) → bỏ qua, không tạo field âm.
        await Store.RemoveOrderedAsync(userId, new Dictionary<Guid, int> { [Guid.NewGuid()] = 3 }, _ct);
        var emptyUser = Guid.CreateVersion7();
        await Store.RemoveOrderedAsync(emptyUser, new Dictionary<Guid, int> { [kept] = 1 }, _ct);

        (await Store.GetAsync(userId, _ct)).Items.ShouldBe([new CartLine(kept, 1)]);
        await using var redis = await ConnectionMultiplexer.ConnectAsync(fixture.RedisConnectionString);
        (await redis.GetDatabase().KeyExistsAsync($"minishop:cart:{emptyUser}")).ShouldBeFalse();
    }

    private async Task AddAsync(Guid userId, Guid productId, int quantity) =>
        (await Store.AddAsync(userId, productId, quantity, _limits, _ct)).Outcome.ShouldBe(CartAddOutcome.Added);

    private static async Task<Dictionary<string, string>> HashAsync(IDatabase db, RedisKey key) =>
        (await db.HashGetAllAsync(key)).ToDictionary(e => e.Name.ToString(), e => e.Value.ToString());
}
