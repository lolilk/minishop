using Mediator;
using Microsoft.AspNetCore.Http.HttpResults;
using MiniShop.Application.Common;
using MiniShop.Application.Features.Catalog;
using MiniShop.Application.Features.Catalog.Commands;
using MiniShop.Application.Features.Catalog.Queries;

namespace MiniShop.Api.Endpoints;

internal static class AdminCategoryEndpoints
{
    /// <summary>
    /// F15 — <c>/api/v1/admin/categories</c>. Gắn vào group <c>/admin</c> nên thừa hưởng AdminOnly (401/403). Lỗi nghiệp
    /// vụ: trùng tên → 409 <c>category.name_conflict</c>; xoá danh mục còn sản phẩm (kể cả đã xoá mềm) → 409
    /// <c>category.has_products</c>; không có → 404; dữ liệu sai → 400 <c>errors.name</c>.
    /// </summary>
    public static RouteGroupBuilder MapAdminCategoryEndpoints(this RouteGroupBuilder admin)
    {
        var categories = admin.MapGroup("/categories").WithTags("AdminCategories");

        categories.MapGet("", ListAsync)
            .WithName("ListAdminCategories")
            .WithSummary("Danh sách danh mục (admin): phân trang, sắp theo tên, kèm số sản phẩm")
            .WithDescription($"pageSize 1–{ListAdminCategoriesQuery.MaxPageSize} (mặc định {ListAdminCategoriesQuery.DefaultPageSize}).")
            .ProducesValidationProblem();

        categories.MapGet("/{id:guid}", GetAsync)
            .WithName("GetAdminCategory")
            .WithSummary("Chi tiết một danh mục (admin)")
            .ProducesProblem(StatusCodes.Status404NotFound);

        categories.MapPost("", CreateAsync)
            .WithName("CreateCategory")
            .WithSummary("Tạo danh mục (201 + Location)")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);

        categories.MapPut("/{id:guid}", UpdateAsync)
            .WithName("UpdateCategory")
            .WithSummary("Đổi tên danh mục")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        categories.MapDelete("/{id:guid}", DeleteAsync)
            .WithName("DeleteCategory")
            .WithSummary("Xoá danh mục; còn sản phẩm (kể cả sản phẩm đã xoá) → 409 category.has_products")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return admin;
    }

    private static async Task<Ok<PagedResult<AdminCategoryDto>>> ListAsync(
        ISender sender,
        CancellationToken cancellationToken,
        int page = ListAdminCategoriesQuery.DefaultPage,
        int pageSize = ListAdminCategoriesQuery.DefaultPageSize) =>
        TypedResults.Ok(await sender.Send(new ListAdminCategoriesQuery(page, pageSize), cancellationToken));

    private static async Task<Ok<AdminCategoryDto>> GetAsync(Guid id, ISender sender, CancellationToken cancellationToken) =>
        TypedResults.Ok(await sender.Send(new GetAdminCategoryQuery(id), cancellationToken));

    private static async Task<Created<AdminCategoryDto>> CreateAsync(
        CreateCategoryRequest request,
        ISender sender,
        CancellationToken cancellationToken)
    {
        var category = await sender.Send(new CreateCategoryCommand(request.Name), cancellationToken);
        return TypedResults.Created($"{ApiEndpoints.V1Prefix}/admin/categories/{category.Id}", category);
    }

    private static async Task<NoContent> UpdateAsync(
        Guid id,
        UpdateCategoryRequest request,
        ISender sender,
        CancellationToken cancellationToken)
    {
        await sender.Send(new UpdateCategoryCommand(id, request.Name), cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> DeleteAsync(Guid id, ISender sender, CancellationToken cancellationToken)
    {
        await sender.Send(new DeleteCategoryCommand(id), cancellationToken);
        return TypedResults.NoContent();
    }
}
