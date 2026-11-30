using System.Globalization;
using MiniShop.Api.Health;
using Serilog;
using Serilog.Events;
using Serilog.Formatting;
using Serilog.Formatting.Compact;
using Serilog.Formatting.Display;

namespace MiniShop.Api.Middleware;

/// <summary>
/// Sink console của Serilog và mức log của dòng log request.
/// </summary>
/// <remarks>
/// Định dạng console lấy từ <c>Logging:ConsoleFormat</c> (<c>Json</c> | <c>Text</c>, env <c>Logging__ConsoleFormat</c>).
/// Không đặt thì: chạy trong container (image .NET đặt <c>DOTNET_RUNNING_IN_CONTAINER=true</c>) → JSON (mỗi event một
/// dòng, đủ property có cấu trúc kể cả <c>CorrelationId</c>, để công cụ gom log đọc); còn lại → text dễ đọc khi dev.
/// </remarks>
internal static class ApiLogging
{
    public const string ConsoleFormatKey = "Logging:ConsoleFormat";

    private const string _textTemplate =
        "[{Timestamp:HH:mm:ss} {Level:u3}] {CorrelationId} {SourceContext}: {Message:lj}{NewLine}{Exception}";

    /// <summary>URL gốc của Seq (vd <c>http://seq:5341</c>, env <c>Seq__ServerUrl</c>). Trống = không có sink Seq.</summary>
    public const string SeqServerUrlKey = "Seq:ServerUrl";

    /// <summary>API key ingest của Seq (tuỳ chọn, env <c>Seq__ApiKey</c>). Không bao giờ ghi ra log.</summary>
    public const string SeqApiKeyKey = "Seq:ApiKey";

    public static LoggerConfiguration WriteToConsole(this LoggerConfiguration logger, IConfiguration configuration) =>
        logger.WriteTo.Console(CreateConsoleFormatter(configuration));

    /// <summary>
    /// Sink Seq (N5) CHỈ khi có <see cref="SeqServerUrlKey"/>; thiếu thì logger giữ nguyên (chỉ console) — app chạy như cũ.
    /// Sink gửi theo lô, nền; Seq không tới được thì chỉ mất log ở Seq (không làm request lỗi, không chặn app).
    /// Seq nhận cùng event với console: mức log, ghim Hosting.Diagnostics ≥ Warning và việc không log secret áp như nhau.
    /// </summary>
    public static LoggerConfiguration WriteToSeqIfConfigured(this LoggerConfiguration logger, IConfiguration configuration) =>
        GetSeqServerUrl(configuration) is { } serverUrl
            ? logger.WriteTo.Seq(
                serverUrl.AbsoluteUri,
                apiKey: configuration[SeqApiKeyKey] is { Length: > 0 } apiKey ? apiKey : null,
                formatProvider: CultureInfo.InvariantCulture)
            : logger;

    /// <summary>
    /// <c>null</c> khi không cấu hình (trống/khoảng trắng). Có giá trị mà không phải URL http(s) tuyệt đối, hoặc chứa
    /// user:password → app dừng lúc khởi động (cấu hình sai thì báo ngay, không lặng lẽ mất log). Thông báo lỗi không
    /// in lại giá trị (có thể chứa thông tin đăng nhập).
    /// </summary>
    internal static Uri? GetSeqServerUrl(IConfiguration configuration)
    {
        var value = configuration[SeqServerUrlKey];
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || uri.UserInfo.Length > 0)
        {
            throw new InvalidOperationException(
                $"Cấu hình '{SeqServerUrlKey}' phải là URL http(s) tuyệt đối, không chứa user:password (vd http://seq:5341). "
                + $"Để trống để tắt Seq; API key đặt ở '{SeqApiKeyKey}'.");
        }

        return uri;
    }

    /// <summary>JSON: <see cref="RenderedCompactJsonFormatter"/> (CLEF, có cả message đã render <c>@m</c>); text: template dev.</summary>
    internal static ITextFormatter CreateConsoleFormatter(IConfiguration configuration) =>
        UseJson(configuration)
            ? new RenderedCompactJsonFormatter()
            : new MessageTemplateTextFormatter(_textTemplate, CultureInfo.InvariantCulture);

    internal static bool UseJson(IConfiguration configuration) =>
        configuration[ConsoleFormatKey] is { Length: > 0 } format
            ? format.Equals("Json", StringComparison.OrdinalIgnoreCase)
            : configuration.GetValue<bool>("DOTNET_RUNNING_IN_CONTAINER");

    /// <summary>
    /// Như mặc định của Serilog (lỗi/5xx → Error, còn lại → Information), riêng health check thành công → Debug: healthcheck
    /// định kỳ của container không làm ngập log. Health check Unhealthy (503) vẫn là Error.
    /// </summary>
    public static LogEventLevel GetRequestLevel(HttpContext context, double elapsedMilliseconds, Exception? exception) =>
        exception is not null || context.Response.StatusCode >= StatusCodes.Status500InternalServerError
            ? LogEventLevel.Error
            : ApiHealthChecks.IsHealthRequest(context) ? LogEventLevel.Debug : LogEventLevel.Information;
}
