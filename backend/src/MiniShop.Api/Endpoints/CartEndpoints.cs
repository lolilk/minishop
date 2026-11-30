using Mediator;
using Microsoft.AspNetCore.Http.HttpResults;
using MiniShop.Api.Security;
using MiniShop.Application.Features.ShoppingCart;
using MiniShop.Application.Features.ShoppingCart.Commands;
using MiniShop.Application.Features.ShoppingCart.Queries;

namespace MiniShop.Api.Endpoints;

internal static class CartEndpoints
{
    /// <summary>
    /// F8, F9 — <c>/api/v1/cart</c>: giỏ của người dùng đang đăng nhập (policy <see cref="AuthorizationPolicies.CustomerOnly"/>
    /// ở group: không token → 401, không phải Customer → 403). Chủ giỏ luôn là claim <c>sub</c> của JWT — không endpoint
    /// nào nhận user id. Mọi thao tác sửa trả lại cả giỏ (<see cref="CartDto"/>) để FE cập nhật một lần.
    /// </summary>
    public static RouteGroupBuilder MapCartEndpoints(this RouteGroupBuilder api)
    {
        var cart = api.MapGroup("/cart")
            .WithTags("Cart")
            .RequireAuthorization(AuthorizationPolicies.CustomerOnly)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        cart.MapGet("", GetAsync)
            .WithName("GetCart")
            .WithSummary("Giỏ hàng hiện tại: tên/giá/ảnh hiện hành; dòng có sản phẩm đã ẩn hoặc xoá có unavailable = true");

        cart.MapDelete("", ClearAsync)
            .WithName("ClearCart")
            .WithSummary("Xoá cả giỏ (idempotent)");

        cart.MapPost("/items", AddItemAsync)
            .WithName("AddCartItem")
            .WithSummary("Thêm sản phẩm vào giỏ (cộng dồn số lượng). Trả giỏ mới")
            .WithDescription($"quantity 1–{CartRules.MaxQuantityPerLine} (mặc định 1). Sản phẩm không có / đang ẩn / đã xoá → 404. "
                + $"Tổng một dòng vượt {CartRules.MaxQuantityPerLine} → 409 cart.quantity_limit; giỏ đã đủ "
                + $"{CartRules.MaxLines} sản phẩm khác nhau → 409 cart.line_limit.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        cart.MapPut("/items/{productId:guid}", UpdateItemAsync)
            .WithName("UpdateCartItem")
            .WithSummary("Đặt số lượng cho một dòng đã có trong giỏ. Trả giỏ mới")
            .WithDescription($"quantity 1–{CartRules.MaxQuantityPerLine}. Dòng không có trong giỏ → 404.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);

        cart.MapDelete("/items/{productId:guid}", RemoveItemAsync)
            .WithName("RemoveCartItem")
            .WithSummary("Bỏ một dòng khỏi giỏ (idempotent). Trả giỏ mới")
            .ProducesValidationProblem();

        return api;
    }

    private static async Task<Ok<CartDto>> GetAsync(ISender sender, CancellationToken cancellationToken) =>
        TypedResults.Ok(await sender.Send(new GetCartQuery(), cancellationToken));

    private static async Task<NoContent> ClearAsync(ISender sender, CancellationToken cancellationToken)
    {
        await sender.Send(new ClearCartCommand(), cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<Ok<CartDto>> AddItemAsync(
        AddCartItemRequest request,
        ISender sender,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(await sender.Send(new AddCartItemCommand(request.ProductId, request.Quantity), cancellationToken));

    private static async Task<Ok<CartDto>> UpdateItemAsync(
        Guid productId,
        UpdateCartItemRequest request,
        ISender sender,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(await sender.Send(new UpdateCartItemQuantityCommand(productId, request.Quantity), cancellationToken));

    private static async Task<Ok<CartDto>> RemoveItemAsync(Guid productId, ISender sender, CancellationToken cancellationToken) =>
        TypedResults.Ok(await sender.Send(new RemoveCartItemCommand(productId), cancellationToken));
}
