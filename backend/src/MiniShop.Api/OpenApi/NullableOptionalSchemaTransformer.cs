using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace MiniShop.Api.OpenApi;

/// <summary>
/// JSON của API bỏ thuộc tính có giá trị null (<c>DefaultIgnoreCondition = WhenWritingNull</c>), nên thuộc tính nullable
/// có thể VẮNG trong response. Bỏ chúng khỏi <c>required</c> để schema khớp payload thật — client orval sinh
/// <c>imageUrl?: string | null</c> thay vì khai báo luôn có mặt.
/// </summary>
internal sealed class NullableOptionalSchemaTransformer : IOpenApiSchemaTransformer
{
    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        if (schema.Required is not { Count: > 0 } required || schema.Properties is null)
        {
            return Task.CompletedTask;
        }

        foreach (var (name, property) in schema.Properties)
        {
            if (property is OpenApiSchema { Type: { } type } && type.HasFlag(JsonSchemaType.Null))
            {
                required.Remove(name);
            }
        }

        return Task.CompletedTask;
    }
}
