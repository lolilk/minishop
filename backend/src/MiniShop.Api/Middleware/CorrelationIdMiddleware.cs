using Serilog.Context;

namespace MiniShop.Api.Middleware;

/// <summary>
/// Gắn correlation id cho mỗi request: nhận header <c>X-Correlation-Id</c> nếu hợp lệ, ngược lại sinh GUID mới. Id được
/// dùng làm <see cref="HttpContext.TraceIdentifier"/> (ProblemDetails trả về dưới tên <c>traceId</c>), đẩy vào LogContext
/// của Serilog (property <c>CorrelationId</c>) và trả lại trong response header.
/// </summary>
/// <remarks>
/// "Hợp lệ" = 1–<see cref="MaxLength"/> ký tự, chỉ gồm chữ/số ASCII và <c>- _ . :</c>. Không tin chuỗi tuỳ ý từ client:
/// xuống dòng, ngoặc nhọn, khoảng trắng, dấu phẩy (nhiều header gộp lại)... bị loại → chống log injection (giả dòng log,
/// chèn template) và header/response splitting. Vẫn nhận GUID, id 32 hex của nginx (<c>$request_id</c>), W3C trace id.
/// Giá trị hợp lệ được trả lại NGUYÊN VĂN để client/proxy đối chiếu được.
/// </remarks>
internal sealed class CorrelationIdMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Correlation-Id";
    public const string LogProperty = "CorrelationId";
    public const int MaxLength = 64;

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = context.Request.Headers.TryGetValue(HeaderName, out var values)
                            && values.Count == 1
                            && IsValid(values[0])
            ? values[0]!
            : Guid.NewGuid().ToString();

        context.TraceIdentifier = correlationId;

        // OnStarting thay vì set ngay: ExceptionHandlerMiddleware gọi Response.Clear() (xoá header) trước khi ghi lỗi.
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });

        using (LogContext.PushProperty(LogProperty, correlationId))
        {
            await next(context);
        }
    }

    internal static bool IsValid(string? value) =>
        !string.IsNullOrEmpty(value)
        && value.Length <= MaxLength
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':');
}
