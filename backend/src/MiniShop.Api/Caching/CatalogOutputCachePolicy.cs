using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace MiniShop.Api.Caching;

/// <summary>
/// Policy output cache cho GET public của catalog. Viết riêng thay vì dùng policy mặc định để mọi điều kiện an toàn nằm
/// ở một chỗ và có test:
/// <list type="bullet">
///   <item>Chỉ GET/HEAD, KHÔNG có <c>Authorization</c>, KHÔNG có <c>Cookie</c>, user chưa xác thực → mới tra và lưu
///   cache. Request có danh tính đi thẳng tới endpoint (vẫn qua HybridCache), không bao giờ nhận bản của người khác.</item>
///   <item>Chỉ lưu response <c>200</c> không có <c>Set-Cookie</c>: 400 (query sai), 404 (SP ẩn/không có), 500 không bị
///   lưu — sản phẩm ẩn được hiện lại thì chi tiết đúng ngay (cùng lý do HybridCache không cache 404).</item>
///   <item>Khoá = path + đúng các query key khai báo; không phụ thuộc Host (Host do client gửi, response không chứa
///   URL tuyệt đối) → không ai tạo entry mới bằng Host giả.</item>
///   <item>Gắn tag để <see cref="OutputCacheCatalogInvalidator"/> xoá khi admin ghi.</item>
/// </list>
/// </summary>
internal sealed class CatalogOutputCachePolicy(
    string[] varyByQueryKeys,
    Func<HttpContext, string[]?> tags) : IOutputCachePolicy
{
    ValueTask IOutputCachePolicy.CacheRequestAsync(OutputCacheContext context, CancellationToken cancellationToken)
    {
        var http = context.HttpContext;
        var options = http.RequestServices.GetRequiredService<IOptions<CatalogOutputCacheOptions>>().Value;
        var entryTags = tags(http);
        var attempt = options.Enabled && entryTags is not null && IsAnonymousSafeRequest(http.Request);

        context.EnableOutputCaching = attempt;
        context.AllowCacheLookup = attempt;
        context.AllowCacheStorage = attempt;
        context.AllowLocking = true; // nhiều request cùng miss → chỉ một request chạy endpoint
        if (!attempt)
        {
            return ValueTask.CompletedTask;
        }

        context.ResponseExpirationTimeSpan = options.Expiration;
        context.CacheVaryByRules.VaryByHost = false;
        context.CacheVaryByRules.QueryKeys = varyByQueryKeys;
        foreach (var tag in entryTags!)
        {
            context.Tags.Add(tag);
        }

        return ValueTask.CompletedTask;
    }

    ValueTask IOutputCachePolicy.ServeFromCacheAsync(OutputCacheContext context, CancellationToken cancellationToken) =>
        ValueTask.CompletedTask;

    ValueTask IOutputCachePolicy.ServeResponseAsync(OutputCacheContext context, CancellationToken cancellationToken)
    {
        var response = context.HttpContext.Response;
        if (response.StatusCode != StatusCodes.Status200OK || !StringValues.IsNullOrEmpty(response.Headers.SetCookie))
        {
            context.AllowCacheStorage = false;
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>Request không mang danh tính nào: response chắc chắn giống nhau cho mọi khách ẩn danh.</summary>
    internal static bool IsAnonymousSafeRequest(HttpRequest request) =>
        (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method))
        && StringValues.IsNullOrEmpty(request.Headers.Authorization)
        && StringValues.IsNullOrEmpty(request.Headers.Cookie)
        && request.HttpContext.User.Identity?.IsAuthenticated != true;
}
