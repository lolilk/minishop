using Mediator;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using MiniShop.Application.Common;
using MiniShop.Application.Features.Catalog;
using MiniShop.Application.Features.Catalog.Commands;
using MiniShop.Application.Features.Catalog.Queries;

namespace MiniShop.Api.Endpoints;

internal static class AdminProductEndpoints
{
    /// <summary>
    /// Giới hạn body của request upload: ảnh tối đa 2 MB + phần đầu/biên multipart. Body lớn hơn bị Kestrel chặn (413)
    /// trước khi đọc hết; file ≤ giới hạn này nhưng &gt; 2 MB tới được handler và nhận 400 <c>errors.file</c> rõ ràng.
    /// </summary>
    internal const long UploadRequestLimit = ProductImage.MaxBytes + (64 * 1024);

    /// <summary>
    /// F16 — <c>/api/v1/admin/products</c>, thừa hưởng AdminOnly từ group <c>/admin</c> (401/403). Lỗi: dữ liệu sai hoặc
    /// danh mục không tồn tại → 400 <c>errors.&lt;field&gt;</c>; ảnh sai định dạng/quá lớn → 400 <c>errors.file</c>;
    /// không có / đã xoá → 404; sửa với <c>version</c> cũ → 409 <c>concurrency_conflict</c>.
    /// </summary>
    public static RouteGroupBuilder MapAdminProductEndpoints(this RouteGroupBuilder admin)
    {
        var products = admin.MapGroup("/products").WithTags("AdminProducts");

        products.MapGet("", ListAsync)
            .WithName("ListAdminProducts")
            .WithSummary("Danh sách sản phẩm (admin): gồm cả sản phẩm đang ẩn, phân trang, mới nhất trước")
            .WithDescription($"pageSize 1–{ListAdminProductsQuery.MaxPageSize} (mặc định {ListAdminProductsQuery.DefaultPageSize}). "
                + "Sản phẩm đã xoá không xuất hiện.")
            .ProducesValidationProblem();

        products.MapGet("/{id:guid}", GetAsync)
            .WithName("GetAdminProduct")
            .WithSummary("Chi tiết một sản phẩm (admin), kèm version để sửa")
            .ProducesProblem(StatusCodes.Status404NotFound);

        products.MapPost("", CreateAsync)
            .WithName("CreateProduct")
            .WithSummary("Tạo sản phẩm (201 + Location)")
            .ProducesValidationProblem();

        products.MapPut("/{id:guid}", UpdateAsync)
            .WithName("UpdateProduct")
            .WithSummary("Sửa sản phẩm; version cũ → 409 concurrency_conflict. Trả bản mới (version mới)")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        products.MapPost("/{id:guid}/visibility", SetVisibilityAsync)
            .WithName("SetProductVisibility")
            .WithSummary("Ẩn/hiện sản phẩm ở trang khách (có hiệu lực ngay)")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        products.MapPost("/{id:guid}/image", UploadImageAsync)
            .WithName("UploadProductImage")
            .WithSummary("Tải lên/thay ảnh sản phẩm (multipart, field \"file\"): JPEG/PNG/WebP, tối đa 2 MB")
            .WithDescription("Định dạng xác định bằng nội dung file (magic bytes), không theo tên hay Content-Type. "
                + "Ảnh được phục vụ tĩnh tại imageUrl trả về.")
            // API xác thực bằng Bearer header (không cookie) → không cần antiforgery cho form.
            .DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(UploadRequestLimit))
            .WithFormOptions(multipartBodyLengthLimit: UploadRequestLimit)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge);

        products.MapDelete("/{id:guid}", DeleteAsync)
            .WithName("DeleteProduct")
            .WithSummary("Xoá (mềm) sản phẩm: biến mất khỏi trang khách và khu quản trị; đơn cũ không đổi")
            .ProducesProblem(StatusCodes.Status404NotFound);

        return admin;
    }

    private static async Task<Ok<PagedResult<AdminProductDto>>> ListAsync(
        ISender sender,
        CancellationToken cancellationToken,
        int page = ListAdminProductsQuery.DefaultPage,
        int pageSize = ListAdminProductsQuery.DefaultPageSize) =>
        TypedResults.Ok(await sender.Send(new ListAdminProductsQuery(page, pageSize), cancellationToken));

    private static async Task<Ok<AdminProductDto>> GetAsync(Guid id, ISender sender, CancellationToken cancellationToken) =>
        TypedResults.Ok(await sender.Send(new GetAdminProductQuery(id), cancellationToken));

    private static async Task<Created<AdminProductDto>> CreateAsync(
        CreateProductRequest request,
        ISender sender,
        CancellationToken cancellationToken)
    {
        var product = await sender.Send(
            new CreateProductCommand(request.Name, request.Description, request.Price, request.CategoryId, request.IsVisible),
            cancellationToken);
        return TypedResults.Created($"{ApiEndpoints.V1Prefix}/admin/products/{product.Id}", product);
    }

    private static async Task<Ok<AdminProductDto>> UpdateAsync(
        Guid id,
        UpdateProductRequest request,
        ISender sender,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(await sender.Send(
            new UpdateProductCommand(id, request.Name, request.Description, request.Price, request.CategoryId, request.Version),
            cancellationToken));

    private static async Task<NoContent> SetVisibilityAsync(
        Guid id,
        SetProductVisibilityRequest request,
        ISender sender,
        CancellationToken cancellationToken)
    {
        await sender.Send(new SetProductVisibilityCommand(id, request.IsVisible), cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<Ok<AdminProductDto>> UploadImageAsync(
        Guid id,
        IFormFile? file,
        ISender sender,
        CancellationToken cancellationToken)
    {
        // Không dùng file.FileName / file.ContentType: tên do kho sinh (GUID), định dạng do magic bytes quyết định.
        await using var content = file?.OpenReadStream();
        return TypedResults.Ok(await sender.Send(
            new UploadProductImageCommand(id, content, file?.Length ?? 0), cancellationToken));
    }

    private static async Task<NoContent> DeleteAsync(Guid id, ISender sender, CancellationToken cancellationToken)
    {
        await sender.Send(new DeleteProductCommand(id), cancellationToken);
        return TypedResults.NoContent();
    }
}
