using Microsoft.Extensions.Options;

namespace MiniShop.Api.Security;

/// <summary>
/// Phòng thủ chiều sâu chống CSRF cho endpoint dựa vào cookie (<c>/auth/refresh</c>, <c>/auth/logout</c>): request
/// có header <c>Origin</c> mà origin đó không đáng tin → 403 ProblemDetails (<c>auth.untrusted_origin</c>), handler
/// không chạy, cookie không bị đụng tới.
/// </summary>
/// <remarks>
/// Đáng tin = một trong:
/// <list type="bullet">
/// <item>không có <c>Origin</c> (client không phải trình duyệt; trình duyệt luôn gửi <c>Origin</c> với POST);</item>
/// <item>nằm trong <c>Cors:AllowedOrigins</c> (cùng danh sách với CORS);</item>
/// <item>cùng origin với API: <c>Sec-Fetch-Site: same-origin</c> (header trình duyệt tự đặt, trang web không giả được)
/// hoặc host:port của <c>Origin</c> trùng <c>Host</c> — trường hợp SPA và API chung origin sau nginx.</item>
/// </list>
/// Lớp chính vẫn là cookie <c>SameSite=Strict</c>; lớp này chặn cả trình duyệt cũ/lỗi không áp SameSite.
/// </remarks>
internal sealed partial class TrustedOriginFilter(IOptions<FrontendCorsOptions> cors, ILogger<TrustedOriginFilter> logger)
    : IEndpointFilter
{
    public const string UntrustedOriginCode = "auth.untrusted_origin";
    private const string _secFetchSiteHeader = "Sec-Fetch-Site";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var request = context.HttpContext.Request;
        var origin = request.Headers.Origin.ToString();
        if (string.IsNullOrEmpty(origin) || IsTrusted(request, origin))
        {
            return await next(context);
        }

        // Không log giá trị Origin: chuỗi do client gửi (tránh log injection), path là đủ để điều tra.
        LogUntrustedOrigin(logger, request.Path);
        return TypedResults.Problem(
            title: "Nguồn gửi yêu cầu không được phép",
            statusCode: StatusCodes.Status403Forbidden,
            extensions: new Dictionary<string, object?> { ["code"] = UntrustedOriginCode });
    }

    private bool IsTrusted(HttpRequest request, string origin) =>
        cors.Value.IsAllowed(origin)
        || string.Equals(request.Headers[_secFetchSiteHeader], "same-origin", StringComparison.OrdinalIgnoreCase)
        || (Uri.TryCreate(origin, UriKind.Absolute, out var uri)
            && request.Host.HasValue
            && string.Equals(uri.Authority, request.Host.Value, StringComparison.OrdinalIgnoreCase));

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rejected cookie-authenticated request to {Path} from an untrusted origin")]
    private static partial void LogUntrustedOrigin(ILogger logger, PathString path);
}
