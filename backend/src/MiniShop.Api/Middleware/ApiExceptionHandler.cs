using System.Text.Json;
using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MiniShop.Api.Presentation;
using MiniShop.Application.Common;
using MiniShop.Domain.Common;
using MiniShop.Domain.Ordering;

namespace MiniShop.Api.Middleware;

/// <summary>
/// Nơi DUY NHẤT chuyển exception thành ProblemDetails (RFC 9457):
/// <list type="bullet">
/// <item><see cref="ValidationException"/> → 400, <c>errors</c> theo field (camelCase, khớp tên field ở FE).</item>
/// <item><see cref="InvalidRequestException"/> → 400, kèm <c>code</c> (vd. đặt hàng khi giỏ trống).</item>
/// <item><see cref="AuthenticationFailedException"/> → 401, thông báo chung (không nói sai email hay sai mật khẩu;
/// refresh hỏng không nói hết hạn hay bị thu hồi), kèm <c>code</c>.</item>
/// <item><see cref="NotFoundException"/>, <see cref="OrderNotOwnedException"/> → 404 (Quy tắc 2: không lộ đơn người khác).</item>
/// <item><see cref="DomainException"/> (gồm chuyển trạng thái sai) → 409, kèm <c>code</c> ổn định cho FE.</item>
/// <item><see cref="DbUpdateConcurrencyException"/> → 409.</item>
/// <item><see cref="PersistenceConflictException"/> (vi phạm unique/khoá ngoại mà handler không tự dịch) → 409 chung.</item>
/// <item><see cref="TooManyRequestsException"/> (vd. gửi lại mã OTP quá sớm) → 429, kèm <c>code</c> và <c>Retry-After</c>.</item>
/// <item><see cref="ServiceUnavailableException"/> (vd. Redis của giỏ không tới được) → 503, kèm <c>code</c>.</item>
/// </list>
/// Exception khác trả <c>false</c> để ExceptionHandlerMiddleware trả 500 chung chung (không lộ message/stack trace).
/// </summary>
internal sealed partial class ApiExceptionHandler(
    IProblemDetailsService problemDetailsService,
    ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public const string ConcurrencyCode = "concurrency_conflict";
    public const string PersistenceConflictCode = "persistence_conflict";

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var problem = Map(exception);
        if (problem is null)
        {
            return false;
        }

        LogHandled(logger, problem.Status!.Value, exception.GetType().Name);
        httpContext.Response.StatusCode = problem.Status.Value;
        if (exception is TooManyRequestsException tooMany)
        {
            // Cùng dạng với rate limiter theo IP: số giây nguyên, làm tròn lên (FE đọc header này để đếm ngược).
            httpContext.Response.Headers.RetryAfter =
                Math.Max(1, (int)Math.Ceiling(tooMany.RetryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
            Exception = exception,
        });
    }

    private static ProblemDetails? Map(Exception exception) => exception switch
    {
        ValidationException validation => new ValidationProblemDetails(ToErrors(validation))
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "Dữ liệu không hợp lệ",
        },
        BadHttpRequestException badRequest => new ProblemDetails
        {
            // Body JSON hỏng, thiếu tham số bắt buộc... Không trả message gốc (có thể lộ tên kiểu nội bộ).
            Status = badRequest.StatusCode,
            Title = "Yêu cầu không hợp lệ",
        },
        InvalidRequestException invalid => new ProblemDetails
        {
            Status = StatusCodes.Status400BadRequest,
            Title = invalid.Message,
            Extensions = { ["code"] = invalid.Code },
        },
        AuthenticationFailedException authentication => new ProblemDetails
        {
            Status = StatusCodes.Status401Unauthorized,
            Title = authentication.Code == AuthenticationFailedException.InvalidRefreshToken
                ? "Phiên đăng nhập không hợp lệ hoặc đã hết hạn, vui lòng đăng nhập lại"
                : "Email hoặc mật khẩu không đúng",
            Extensions = { ["code"] = authentication.Code },
        },
        NotFoundException notFound => new ProblemDetails
        {
            Status = StatusCodes.Status404NotFound,
            Title = "Không tìm thấy",
            Detail = notFound.Message,
        },
        OrderNotOwnedException => new ProblemDetails
        {
            // Cố ý giống hệt "không tồn tại": không detail, không code.
            Status = StatusCodes.Status404NotFound,
            Title = "Không tìm thấy",
        },
        InvalidOrderStateTransitionException transition => Conflict(
            "Trạng thái đơn không cho phép thao tác này", TransitionDetail(transition), transition.Code),
        DomainException domain => Conflict("Vi phạm quy tắc nghiệp vụ", domain.Message, domain.Code),
        DbUpdateConcurrencyException => Conflict(
            "Dữ liệu đã bị người khác thay đổi, vui lòng tải lại", detail: null, ConcurrencyCode),
        PersistenceConflictException => Conflict(
            "Dữ liệu xung đột với dữ liệu hiện có, vui lòng tải lại", detail: null, PersistenceConflictCode),
        TooManyRequestsException tooMany => new ProblemDetails
        {
            Status = StatusCodes.Status429TooManyRequests,
            Title = tooMany.Message,
            Extensions = { ["code"] = tooMany.Code },
        },
        ServiceUnavailableException unavailable => new ProblemDetails
        {
            // Không trả message gốc của thư viện (có thể lộ địa chỉ máy chủ Redis).
            Status = StatusCodes.Status503ServiceUnavailable,
            Title = unavailable.Message,
            Extensions = { ["code"] = unavailable.Code },
        },
        _ => null,
    };

    private static ProblemDetails Conflict(string title, string? detail, string code) => new()
    {
        Status = StatusCodes.Status409Conflict,
        Title = title,
        Detail = detail,
        Extensions = { ["code"] = code },
    };

    /// <summary>Vd. "Không thể hoàn thành đơn đang ở trạng thái Mới." — hiện thẳng trong toast của FE.</summary>
    internal static string TransitionDetail(InvalidOrderStateTransitionException transition)
    {
        var action = transition.Action switch
        {
            "confirm" => "xác nhận",
            "complete" => "hoàn thành",
            "cancel" => "huỷ",
            var other => other,
        };
        return $"Không thể {action} đơn đang ở trạng thái {transition.From.ToDisplayName()}.";
    }

    private static Dictionary<string, string[]> ToErrors(ValidationException exception) =>
        exception.Errors
            .GroupBy(failure => ToCamelCasePath(failure.PropertyName), StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group.Select(failure => failure.ErrorMessage).Distinct(StringComparer.Ordinal).ToArray(),
                StringComparer.Ordinal);

    /// <summary><c>Items[0].Quantity</c> → <c>items[0].quantity</c>: camelCase từng đoạn, khớp JSON của FE.</summary>
    internal static string ToCamelCasePath(string propertyName) =>
        string.Join('.', propertyName.Split('.').Select(JsonNamingPolicy.CamelCase.ConvertName));

    [LoggerMessage(Level = LogLevel.Warning, Message = "Request failed with {StatusCode} ({ExceptionType})")]
    private static partial void LogHandled(ILogger logger, int statusCode, string exceptionType);
}
