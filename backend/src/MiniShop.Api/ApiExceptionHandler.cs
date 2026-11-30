using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using MiniShop.Application;
using MiniShop.Domain;

namespace MiniShop.Api;

/// <summary>Xử lý lỗi tập trung: exception → ProblemDetails với mã HTTP đúng (đề BE#6).</summary>
internal sealed class ApiExceptionHandler(IProblemDetailsService problems, ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception ex, CancellationToken ct)
    {
        ProblemDetails problem = ex switch
        {
            ValidationException v => new HttpValidationProblemDetails(
                v.Errors.GroupBy(e => char.ToLowerInvariant(e.PropertyName[0]) + e.PropertyName[1..])
                    .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).Distinct().ToArray()))
            { Status = 400, Title = "Dữ liệu không hợp lệ" },
            BadHttpRequestException => new ProblemDetails { Status = 400, Title = "Yêu cầu không hợp lệ" },
            UnauthorizedException => new ProblemDetails { Status = 401, Title = ex.Message },
            NotFoundException => new ProblemDetails { Status = 404, Title = ex.Message },
            DomainException => new ProblemDetails { Status = 409, Title = ex.Message },
            _ => new ProblemDetails { Status = 500, Title = "Lỗi hệ thống" },
        };
        if (problem.Status == 500) logger.LogError(ex, "Lỗi không xử lý được");
        http.Response.StatusCode = problem.Status!.Value;
        return await problems.TryWriteAsync(new ProblemDetailsContext { HttpContext = http, ProblemDetails = problem, Exception = ex });
    }
}

/// <summary>Người dùng hiện tại đọc từ JWT (claim sub, email).</summary>
internal sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public Guid? UserId => Guid.TryParse(accessor.HttpContext?.User.FindFirst("sub")?.Value, out var id) ? id : null;
    public string? Email => accessor.HttpContext?.User.FindFirst("email")?.Value;
}
