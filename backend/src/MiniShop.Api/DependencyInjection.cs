using System.Text.Json.Serialization;
using Mediator;
using MiniShop.Api.Caching;
using MiniShop.Api.Middleware;
using MiniShop.Api.OpenApi;
using MiniShop.Api.Realtime;
using MiniShop.Api.Security;
using MiniShop.Application.Behaviors;

namespace MiniShop.Api;

public static class DependencyInjection
{
    /// <summary>
    /// Đăng ký tầng Api: Mediator (source generator) + pipeline, ProblemDetails + <see cref="ApiExceptionHandler"/>,
    /// JSON, OpenAPI, ForwardedHeaders (proxy tin cậy), rate limiter (login), policy phân quyền, đăng nhập Google (N11, chỉ
    /// khi có cấu hình), CORS cho SPA, SignalR (N8), output cache cho catalog public (N10)
    /// cùng handler domain event của Api. Xác thực JWT đăng ký ở Infrastructure.
    /// </summary>
    public static IServiceCollection AddApi(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddMediator((MediatorOptions options) =>
        {
            // Scoped: handler dùng repository/DbContext (scoped).
            options.ServiceLifetime = ServiceLifetime.Scoped;
            options.Assemblies = [typeof(Application.AssemblyReference)];
            // Thứ tự = thứ tự bọc: Logging (ngoài cùng) → Validation → handler.
            options.PipelineBehaviors = [typeof(LoggingBehavior<,>), typeof(ValidationBehavior<,>)];
        });

        services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
        {
            // traceId = correlation id (CorrelationIdMiddleware) để đối chiếu với log và header X-Correlation-Id.
            context.ProblemDetails.Extensions["traceId"] = context.HttpContext.TraceIdentifier;
            context.ProblemDetails.Instance ??= context.HttpContext.Request.Path;
        });
        services.AddExceptionHandler<ApiExceptionHandler>();

        services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
            options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
            // Số là số: không nhận "12" dạng chuỗi (mặc định web cho phép) → OpenAPI ghi integer/number thay vì
            // integer|string, client sinh kiểu number gọn.
            options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
        });

        services.AddProxyForwardedHeaders();
        services.AddApiRateLimiting();
        services.AddApiAuthorization();
        services.AddGoogleLogin(configuration);
        services.AddHostedService<SampleSigningKeyCheck>();
        services.AddFrontendCors();
        services.AddRealtime();
        services.AddCatalogOutputCache(); // N10: sau AddInfrastructure (bọc ICatalogCacheInvalidator)

        services.AddOpenApi("v1", options =>
        {
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Info.Title = "MiniShop API";
                document.Info.Version = "v1";
                return Task.CompletedTask;
            });
            options.AddSchemaTransformer<ProblemDetailsSchemaTransformer>();
            options.AddSchemaTransformer<NullableOptionalSchemaTransformer>();
        });

        return services;
    }
}
