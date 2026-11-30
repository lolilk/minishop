using Mediator;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.OpenApi;
using MiniShop.Api.Middleware;
using MiniShop.Application.Common;
using MiniShop.Application.Features.Orders;
using MiniShop.Application.Features.Orders.Commands;
using MiniShop.Application.Features.Orders.Queries;
using MiniShop.Domain.Ordering;

namespace MiniShop.Api.Endpoints;

internal static class AdminOrderEndpoints
{
    /// <summary>
    /// F17–F19 — <c>/api/v1/admin/orders</c>. Gắn vào group <c>/admin</c> nên thừa hưởng AdminOnly (chưa đăng nhập → 401,
    /// khách → 403). Admin thấy đơn của mọi khách; giá từng dòng là snapshot lúc đặt (Quy tắc 1).
    /// </summary>
    public static RouteGroupBuilder MapAdminOrderEndpoints(this RouteGroupBuilder admin)
    {
        var orders = admin.MapGroup("/orders").WithTags("AdminOrders");

        orders.MapGet("", ListAsync)
            .WithName("ListAdminOrders")
            .WithSummary("Danh sách đơn (admin): lọc theo trạng thái, mới nhất trước, phân trang")
            .WithDescription("status: New | Confirmed | Completed | Cancelled (bỏ trống = tất cả). "
                + $"pageSize 1–{ListOrdersQuery.MaxPageSize} (mặc định {ListOrdersQuery.DefaultPageSize}).")
            .ProducesValidationProblem();

        // Đăng ký trước "/{id:guid}" cho dễ đọc; ràng buộc :guid vốn đã không khớp "stats".
        orders.MapGet("/stats/daily", GetDailyStatsAsync)
            .WithName("GetAdminDailyOrderStats")
            .WithSummary("Thống kê đơn theo ngày (admin): số đơn, doanh thu, số đơn theo trạng thái")
            .WithDescription(
                $"from/to dạng {GetDailyOrderStatsQuery.DateFormat}, tính cả hai đầu, chia ngày theo giờ shop "
                + $"({ShopTimeZone.Id}). Bỏ trống to = hôm nay; bỏ trống from = to lùi "
                + $"{GetDailyOrderStatsQuery.DefaultDays - 1} ngày ({GetDailyOrderStatsQuery.DefaultDays} ngày gần nhất). "
                + $"Tối đa {GetDailyOrderStatsQuery.MaxDays} ngày; from > to hoặc sai định dạng → 400. "
                + "days có đủ mọi ngày trong khoảng (ngày không có đơn = 0). orderCount gồm cả đơn đã huỷ; revenue chỉ "
                + "cộng đơn KHÔNG bị huỷ; đếm theo trạng thái hiện tại của đơn.")
            .AddOpenApiOperationTransformer((operation, _, _) =>
            {
                foreach (var parameter in operation.Parameters?.OfType<OpenApiParameter>() ?? [])
                {
                    if (parameter is { Name: "from" or "to", Schema: OpenApiSchema schema })
                    {
                        schema.Format = "date";
                        parameter.Description = parameter.Name == "from"
                            ? "Ngày đầu (yyyy-MM-dd, giờ shop). Bỏ trống = to lùi 29 ngày."
                            : "Ngày cuối, tính cả ngày này (yyyy-MM-dd, giờ shop). Bỏ trống = hôm nay.";
                    }
                }

                return Task.CompletedTask;
            })
            .ProducesValidationProblem();

        orders.MapGet("/{id:guid}", GetAsync)
            .WithName("GetAdminOrder")
            .WithSummary("Chi tiết đơn (admin): thông tin khách, địa chỉ giao hàng, các dòng với giá lúc đặt")
            .ProducesProblem(StatusCodes.Status404NotFound);

        // F19: endpoint hành động, mỗi cái gọi đúng một method Domain (skill API: không PATCH {status}).
        orders.MapPost("/{id:guid}/confirm", ConfirmAsync)
            .WithName("ConfirmAdminOrder")
            .WithSummary("Xác nhận đơn (New → Confirmed). Trả chi tiết đơn sau khi đổi")
            .WithTransitionProblems();

        orders.MapPost("/{id:guid}/complete", CompleteAsync)
            .WithName("CompleteAdminOrder")
            .WithSummary("Hoàn thành đơn (Confirmed → Completed). Trả chi tiết đơn sau khi đổi")
            .WithTransitionProblems();

        orders.MapPost("/{id:guid}/cancel", CancelAsync)
            .WithName("CancelAdminOrder")
            .WithSummary("Huỷ đơn (New → Cancelled; đơn đã xác nhận không huỷ được). Trả chi tiết đơn sau khi đổi")
            .WithTransitionProblems();

        return admin;
    }

    private static RouteHandlerBuilder WithTransitionProblems(this RouteHandlerBuilder endpoint) =>
        endpoint
            .WithDescription("404: không có đơn. 409: trạng thái hiện tại không cho phép (code "
                + $"{InvalidOrderStateTransitionException.ErrorCode}) hoặc đơn vừa bị người khác thay đổi (code "
                + $"{ApiExceptionHandler.ConcurrencyCode}) — tải lại đơn rồi thử lại.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

    private static async Task<Ok<PagedResult<AdminOrderSummaryDto>>> ListAsync(
        ISender sender,
        CancellationToken cancellationToken,
        OrderStatus? status = null,
        int page = ListOrdersQuery.DefaultPage,
        int pageSize = ListOrdersQuery.DefaultPageSize) =>
        TypedResults.Ok(await sender.Send(new ListOrdersQuery(status, page, pageSize), cancellationToken));

    private static async Task<Ok<DailyOrderStatsDto>> GetDailyStatsAsync(
        ISender sender,
        CancellationToken cancellationToken,
        string? from = null,
        string? to = null) =>
        TypedResults.Ok(await sender.Send(new GetDailyOrderStatsQuery(from, to), cancellationToken));

    private static async Task<Ok<AdminOrderDetailDto>> GetAsync(Guid id, ISender sender, CancellationToken cancellationToken) =>
        TypedResults.Ok(await sender.Send(new GetOrderQuery(id), cancellationToken));

    private static async Task<Ok<AdminOrderDetailDto>> ConfirmAsync(Guid id, ISender sender, CancellationToken cancellationToken) =>
        TypedResults.Ok(await sender.Send(new ConfirmOrderCommand(id), cancellationToken));

    private static async Task<Ok<AdminOrderDetailDto>> CompleteAsync(Guid id, ISender sender, CancellationToken cancellationToken) =>
        TypedResults.Ok(await sender.Send(new CompleteOrderCommand(id), cancellationToken));

    private static async Task<Ok<AdminOrderDetailDto>> CancelAsync(Guid id, ISender sender, CancellationToken cancellationToken) =>
        TypedResults.Ok(await sender.Send(new CancelOrderCommand(id), cancellationToken));
}
