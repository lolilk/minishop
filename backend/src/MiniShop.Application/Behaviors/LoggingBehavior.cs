using System.Diagnostics;
using Mediator;
using Microsoft.Extensions.Logging;

namespace MiniShop.Application.Behaviors;

/// <summary>
/// Ghi tên message và thời gian xử lý. Cố ý KHÔNG log nội dung message (có thể chứa mật khẩu, token,
/// thông tin giao hàng). Correlation id đi theo LogContext do middleware của Api gắn.
/// </summary>
public sealed partial class LoggingBehavior<TMessage, TResponse>(ILogger<LoggingBehavior<TMessage, TResponse>> logger)
    : IPipelineBehavior<TMessage, TResponse>
    where TMessage : notnull, IMessage
{
    public async ValueTask<TResponse> Handle(
        TMessage message,
        MessageHandlerDelegate<TMessage, TResponse> next,
        CancellationToken cancellationToken)
    {
        var messageName = typeof(TMessage).Name;
        var started = Stopwatch.GetTimestamp();
        try
        {
            var response = await next(message, cancellationToken);
            var elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            LogHandled(logger, messageName, elapsedMs);
            return response;
        }
        catch (Exception ex)
        {
            // Chỉ log loại lỗi; chi tiết do ApiExceptionHandler/ExceptionHandlerMiddleware log một lần.
            var elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            var exceptionType = ex.GetType().Name;
            LogFailed(logger, messageName, exceptionType, elapsedMs);
            throw;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Handled {MessageName} in {ElapsedMs:0.0} ms")]
    private static partial void LogHandled(ILogger logger, string messageName, double elapsedMs);

    [LoggerMessage(Level = LogLevel.Information, Message = "{MessageName} failed with {ExceptionType} after {ElapsedMs:0.0} ms")]
    private static partial void LogFailed(ILogger logger, string messageName, string exceptionType, double elapsedMs);
}
