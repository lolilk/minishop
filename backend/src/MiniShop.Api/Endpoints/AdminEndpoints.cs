using Mediator;
using MiniShop.Application;

namespace MiniShop.Api.Endpoints;

public sealed record NameRequest(string Name);
public sealed record ProductRequest(string Name, string Description, decimal Price, Guid CategoryId);
public sealed record VisibilityRequest(bool Hidden);
public sealed record StatusRequest(string Action);
public sealed record ImageResponse(string ImageUrl);

internal static class AdminEndpoints
{
    public static void MapAdminEndpoints(this RouteGroupBuilder api)
    {
        var admin = api.MapGroup("/admin").WithTags("Admin").RequireAuthorization("Admin");

        admin.MapGet("/categories", async (ISender s, CancellationToken ct) => TypedResults.Ok(await s.Send(new GetCategoriesQuery(), ct)))
            .WithName("AdminGetCategories");
        admin.MapPost("/categories", async (NameRequest body, ISender s, CancellationToken ct) =>
        {
            var created = await s.Send(new CreateCategoryCommand(body.Name), ct);
            return TypedResults.Created($"/api/v1/admin/categories/{created.Id}", created);
        }).WithName("CreateCategory");
        admin.MapPut("/categories/{id:guid}", async (Guid id, NameRequest body, ISender s, CancellationToken ct) =>
            TypedResults.Ok(await s.Send(new UpdateCategoryCommand(id, body.Name), ct))).WithName("UpdateCategory");
        admin.MapDelete("/categories/{id:guid}", async (Guid id, ISender s, CancellationToken ct) =>
        {
            await s.Send(new DeleteCategoryCommand(id), ct);
            return TypedResults.NoContent();
        }).WithName("DeleteCategory");

        admin.MapGet("/products", async (string? search, int? page, int? pageSize, ISender s, CancellationToken ct) =>
            TypedResults.Ok(await s.Send(new GetAdminProductsQuery(search, page ?? 1, pageSize ?? 10), ct))).WithName("AdminGetProducts");
        admin.MapPost("/products", async (ProductRequest b, ISender s, CancellationToken ct) =>
        {
            var created = await s.Send(new SaveProductCommand(null, b.Name, b.Description, b.Price, b.CategoryId), ct);
            return TypedResults.Created($"/api/v1/products/{created.Id}", created);
        }).WithName("CreateProduct");
        admin.MapPut("/products/{id:guid}", async (Guid id, ProductRequest b, ISender s, CancellationToken ct) =>
            TypedResults.Ok(await s.Send(new SaveProductCommand(id, b.Name, b.Description, b.Price, b.CategoryId), ct)))
            .WithName("UpdateProduct");
        admin.MapDelete("/products/{id:guid}", async (Guid id, ISender s, CancellationToken ct) =>
        {
            await s.Send(new DeleteProductCommand(id), ct);
            return TypedResults.NoContent();
        }).WithName("DeleteProduct");
        admin.MapPut("/products/{id:guid}/visibility", async (Guid id, VisibilityRequest b, ISender s, CancellationToken ct) =>
        {
            await s.Send(new SetProductVisibilityCommand(id, b.Hidden), ct);
            return TypedResults.NoContent();
        }).WithName("SetProductVisibility");
        admin.MapPost("/products/{id:guid}/image", async (Guid id, IFormFile file, ISender s, CancellationToken ct) =>
        {
            await using var stream = file.OpenReadStream();
            var url = await s.Send(new UploadProductImageCommand(id, file.FileName, file.ContentType, file.Length, stream), ct);
            return TypedResults.Ok(new ImageResponse(url));
        }).DisableAntiforgery().WithName("UploadProductImage"); // API dùng JWT trong header, không dùng cookie → không cần antiforgery

        admin.MapGet("/orders", async (string? status, int? page, int? pageSize, ISender s, CancellationToken ct) =>
            TypedResults.Ok(await s.Send(new GetOrdersQuery(status, page ?? 1, pageSize ?? 10), ct))).WithName("AdminGetOrders");
        admin.MapGet("/orders/{id:guid}", async (Guid id, ISender s, CancellationToken ct) =>
            TypedResults.Ok(await s.Send(new GetOrderQuery(id), ct))).WithName("AdminGetOrder");
        admin.MapPost("/orders/{id:guid}/status", async (Guid id, StatusRequest b, ISender s, CancellationToken ct) =>
        {
            await s.Send(new ChangeOrderStatusCommand(id, b.Action), ct);
            return TypedResults.NoContent();
        }).WithName("ChangeOrderStatus");
    }
}
