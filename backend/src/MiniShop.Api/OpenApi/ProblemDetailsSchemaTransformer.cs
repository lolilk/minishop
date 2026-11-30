using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace MiniShop.Api.OpenApi;

/// <summary>
/// Khai báo trong OpenAPI các extension mà API luôn/có thể thêm vào ProblemDetails, để client sinh bằng orval có type:
/// <c>code</c> (mã lỗi máy đọc, vd. <c>auth.invalid_credentials</c> — FE rẽ nhánh theo mã, không theo <c>title</c>) và
/// <c>traceId</c> (correlation id, khớp header <c>X-Correlation-Id</c> và log).
/// </summary>
internal sealed class ProblemDetailsSchemaTransformer : IOpenApiSchemaTransformer
{
    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        if (!typeof(ProblemDetails).IsAssignableFrom(context.JsonTypeInfo.Type))
        {
            return Task.CompletedTask;
        }

        schema.Properties ??= new Dictionary<string, IOpenApiSchema>();
        schema.Properties["code"] = new OpenApiSchema
        {
            Type = JsonSchemaType.String | JsonSchemaType.Null,
            Description = "Mã lỗi máy đọc được (vd. auth.invalid_credentials, auth.untrusted_origin); không có với lỗi chung.",
        };
        schema.Properties["traceId"] = new OpenApiSchema
        {
            Type = JsonSchemaType.String,
            Description = "Correlation id của request (trùng header X-Correlation-Id), dùng để tra log.",
        };

        return Task.CompletedTask;
    }
}
