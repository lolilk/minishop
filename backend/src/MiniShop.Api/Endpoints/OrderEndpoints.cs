using Mediator;
using Microsoft.AspNetCore.Http.HttpResults;
using MiniShop.Api.Middleware;
using MiniShop.Api.Security;
using MiniShop.Application.Common;
using MiniShop.Application.Features.Orders;
using MiniShop.Application.Features.Orders.Commands;
using MiniShop.Application.Features.Orders.Queries;
using MiniShop.Domain.Ordering;

namespace MiniShop.Api.Endpoints;

internal static class OrderEndpoints
{
    /// <summary>
    /// F10 (T4.2) — <c>/api/v1/orders</c> của khách (policy <see cref="AuthorizationPolicies.CustomerOnly"/> ở group:
    /// không token → 401, không phải Customer → 403). Chủ đơn luôn là claim <c>sub</c> của JWT. "Đơn của tôi"
    /// (<c>/orders/mine</c>, F11–F13, T4.3) chỉ thấy/huỷ đơn có <c>customer_id</c> = <c>sub</c>; đơn người khác → 404.
    /// </summary>
    public static RouteGroupBuilder MapOrderEndpoints(this RouteGroupBuilder api)
    {
        var orders = api.MapGroup("/orders")
            .WithTags("Orders")
            .RequireAuthorization(AuthorizationPolicies.CustomerOnly)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        orders.MapPost("", PlaceOrderAsync)
            .WithName("PlaceOrder")
            .WithSummary("Đặt hàng (COD) từ giỏ hiện tại; giá chốt theo giá lúc đặt. Thành công thì giỏ được xoá")
            .WithDescription("400: errors.name/phone/address, hoặc giỏ trống (code "
                + $"{OrderErrors.EmptyCartCode}). 409: giỏ có sản phẩm đã ẩn/xoá ({OrderErrors.ProductUnavailableCode}, "
                + $"giỏ giữ nguyên), hoặc đang có lần đặt khác chạy ({OrderErrors.CheckoutInProgressCode}). "
                + "503: giỏ (Redis) tạm không khả dụng.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);

        var mine = orders.MapGroup("/mine");

        mine.MapGet("", ListMyOrdersAsync)
            .WithName("ListMyOrders")
            .WithSummary("Lịch sử đơn của tôi, mới nhất trước, phân trang")
            .WithDescription($"pageSize 1–{ListMyOrdersQuery.MaxPageSize} (mặc định {ListMyOrdersQuery.DefaultPageSize}).")
            .ProducesValidationProblem();

        mine.MapGet("/{id:guid}", GetMyOrderAsync)
            .WithName("GetMyOrder")
            .WithSummary("Chi tiết đơn của tôi; tên và giá là giá lúc đặt. Không có hoặc của người khác → 404")
            .ProducesProblem(StatusCodes.Status404NotFound);

        mine.MapPost("/{id:guid}/cancel", CancelMyOrderAsync)
            .WithName("CancelMyOrder")
            .WithSummary("Huỷ đơn của tôi (chỉ khi trạng thái New). Trả chi tiết đơn sau khi huỷ")
            .WithDescription("404: không có hoặc không phải đơn của bạn. 409: đơn không còn New (code "
                + $"{InvalidOrderStateTransitionException.ErrorCode}) hoặc vừa bị thay đổi song song (code "
                + $"{ApiExceptionHandler.ConcurrencyCode}).")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return api;
    }

    /// <summary>
    /// URL chi tiết đơn của khách (bảng endpoint skill API: <c>GET /api/v1/orders/mine/{id}</c>, endpoint làm ở T4.3).
    /// </summary>
    internal static string MyOrderLocation(Guid orderId) => $"{ApiEndpoints.V1Prefix}/orders/mine/{orderId}";

    private static async Task<Ok<PagedResult<MyOrderSummaryDto>>> ListMyOrdersAsync(
        ISender sender,
        CancellationToken cancellationToken,
        int page = ListMyOrdersQuery.DefaultPage,
        int pageSize = ListMyOrdersQuery.DefaultPageSize) =>
        TypedResults.Ok(await sender.Send(new ListMyOrdersQuery(page, pageSize), cancellationToken));

    private static async Task<Ok<MyOrderDetailDto>> GetMyOrderAsync(Guid id, ISender sender, CancellationToken cancellationToken) =>
        TypedResults.Ok(await sender.Send(new GetMyOrderQuery(id), cancellationToken));

    private static async Task<Ok<MyOrderDetailDto>> CancelMyOrderAsync(Guid id, ISender sender, CancellationToken cancellationToken) =>
        TypedResults.Ok(await sender.Send(new CancelMyOrderCommand(id), cancellationToken));

    private static async Task<Created<PlaceOrderResult>> PlaceOrderAsync(
        PlaceOrderRequest request,
        ISender sender,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(
            new PlaceOrderCommand(request.Name ?? string.Empty, request.Phone ?? string.Empty, request.Address ?? string.Empty),
            cancellationToken);
        return TypedResults.Created(MyOrderLocation(result.OrderId), result);
    }
}
