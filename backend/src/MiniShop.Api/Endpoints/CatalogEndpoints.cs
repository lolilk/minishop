using Mediator;
using Microsoft.AspNetCore.Http.HttpResults;
using MiniShop.Api.Caching;
using MiniShop.Application.Common;
using MiniShop.Application.Features.Catalog;
using MiniShop.Application.Features.Catalog.Queries;

namespace MiniShop.Api.Endpoints;

internal static class CatalogEndpoints
{
    /// <summary>
    /// Catalog public (F1–F4): <c>/api/v1/products</c>, <c>/api/v1/products/{id}</c>, <c>/api/v1/categories</c>.
    /// AllowAnonymous có chủ đích (khách chưa đăng nhập vẫn xem hàng). Quy tắc 3 nằm trong query service: sản phẩm ẩn
    /// hoặc đã xoá không có trong danh sách và trả 404 ở chi tiết. Output cache (N10, <see cref="CatalogOutputCache"/>)
    /// chỉ phục vụ request ẩn danh và chỉ lưu 200; admin ghi → xoá theo tag.
    /// </summary>
    public static RouteGroupBuilder MapCatalogEndpoints(this RouteGroupBuilder api)
    {
        var products = api.MapGroup("/products").WithTags("Catalog").AllowAnonymous();

        products.MapGet("", ListProductsAsync)
            .WithName("ListProducts")
            .WithSummary("Danh sách sản phẩm đang bán: phân trang, lọc danh mục, tìm theo tên, sắp xếp")
            .WithDescription("sort: newest (mặc định) | price_asc | price_desc | name_asc. pageSize 1–50 (mặc định 12). "
                + "search: chuỗi con của tên, không phân biệt hoa thường, tối đa 100 ký tự.")
            .ProducesValidationProblem()
            .CacheOutput(CatalogOutputCache.ProductList);

        products.MapGet("/{id:guid}", GetProductAsync)
            .WithName("GetProduct")
            .WithSummary("Chi tiết sản phẩm đang bán (ẩn hoặc đã xoá → 404)")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .CacheOutput(CatalogOutputCache.ProductDetail);

        api.MapGroup("/categories").WithTags("Catalog").AllowAnonymous()
            .MapGet("", ListCategoriesAsync)
            .WithName("ListCategories")
            .WithSummary("Danh sách danh mục, sắp theo tên")
            .CacheOutput(CatalogOutputCache.Categories);

        return api;
    }

    private static async Task<Ok<PagedResult<ProductSummaryDto>>> ListProductsAsync(
        ISender sender,
        CancellationToken cancellationToken,
        int page = ListProductsQuery.DefaultPage,
        int pageSize = ListProductsQuery.DefaultPageSize,
        Guid? categoryId = null,
        string? search = null,
        string? sort = null) =>
        TypedResults.Ok(await sender.Send(new ListProductsQuery(page, pageSize, categoryId, search, sort), cancellationToken));

    private static async Task<Ok<ProductDetailDto>> GetProductAsync(Guid id, ISender sender, CancellationToken cancellationToken) =>
        TypedResults.Ok(await sender.Send(new GetProductQuery(id), cancellationToken));

    private static async Task<Ok<IReadOnlyList<CategoryDto>>> ListCategoriesAsync(ISender sender, CancellationToken cancellationToken) =>
        TypedResults.Ok(await sender.Send(new ListCategoriesQuery(), cancellationToken));
}
