using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using MiniShop.Application;

namespace MiniShop.Infrastructure;

/// <summary>Giỏ hàng: 1 key Redis cho mỗi người dùng, giá trị JSON, tự hết hạn sau 7 ngày không đụng tới.</summary>
internal sealed class RedisCartStore(IDistributedCache redis) : ICartStore
{
    private static readonly DistributedCacheEntryOptions Ttl = new() { SlidingExpiration = TimeSpan.FromDays(7) };

    private static string Key(Guid userId) => $"cart:{userId}";

    public async Task<Dictionary<Guid, int>> GetAsync(Guid userId, CancellationToken ct)
    {
        var json = await redis.GetStringAsync(Key(userId), ct);
        return json is null ? [] : JsonSerializer.Deserialize<Dictionary<Guid, int>>(json) ?? [];
    }

    public Task SaveAsync(Guid userId, Dictionary<Guid, int> items, CancellationToken ct) =>
        items.Count == 0 ? ClearAsync(userId, ct) : redis.SetStringAsync(Key(userId), JsonSerializer.Serialize(items), Ttl, ct);

    public Task ClearAsync(Guid userId, CancellationToken ct) => redis.RemoveAsync(Key(userId), ct);
}

/// <summary>Ảnh lưu vào thư mục (volume Docker), trả URL tĩnh /uploads/... (đề: Lưu file).</summary>
internal sealed class LocalImageStorage(IConfiguration config) : IImageStorage
{
    public async Task<string> SaveAsync(Stream content, string extension, CancellationToken ct)
    {
        var folder = config["Storage:ImagesPath"] ?? "uploads";
        Directory.CreateDirectory(folder);
        var name = $"{Guid.NewGuid():N}{extension}"; // tên mới: không dùng tên file người dùng gửi
        await using var file = File.Create(Path.Combine(folder, name));
        await content.CopyToAsync(file, ct);
        return $"/uploads/{name}";
    }
}
