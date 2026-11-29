using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using MiniShop.Application;
using MiniShop.Domain;

namespace MiniShop.Api;

/// <summary>Xử lý lỗi tập trung: exception → ProblemDetails với mã HTTP đúng.</summary>
internal sealed class ApiExceptionHandler(IProblemDetailsService problems) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception ex, CancellationToken ct)
    {
        ProblemDetails problem = ex switch
        {
            ValidationException v => new HttpValidationProblemDetails(
                v.Errors.GroupBy(e => char.ToLowerInvariant(e.PropertyName[0]) + e.PropertyName[1..])
                    .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray()))
            { Status = 400, Title = "Dữ liệu không hợp lệ" },
            NotFoundException => new ProblemDetails { Status = 404, Title = ex.Message },
            DomainException => new ProblemDetails { Status = 409, Title = ex.Message },
            _ => new ProblemDetails { Status = 500, Title = "Lỗi hệ thống" },
        };
        http.Response.StatusCode = problem.Status!.Value;
        return await problems.TryWriteAsync(new ProblemDetailsContext { HttpContext = http, ProblemDetails = problem, Exception = ex });
    }
}
