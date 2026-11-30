using Mediator;
using MiniShop.Application;

namespace MiniShop.Api.Endpoints;

public sealed record QuantityRequest(int Quantity);

internal static class CustomerEndpoints
{
    public static void MapCustomerEndpoints(this RouteGroupBuilder api)
    {
        var cart = api.MapGroup("/cart").WithTags("Cart").RequireAuthorization("Customer");
        cart.MapGet("", async (ISender s, CancellationToken ct) => TypedResults.Ok(await s.Send(new GetCartQuery(), ct))).WithName("GetCart");
        cart.MapPost("/items", async (AddToCartCommand body, ISender s, CancellationToken ct) =>
            TypedResults.Ok(await s.Send(body, ct))).WithName("AddToCart");
        cart.MapPut("/items/{productId:guid}", async (Guid productId, QuantityRequest body, ISender s, CancellationToken ct) =>
            TypedResults.Ok(await s.Send(new UpdateCartItemCommand(productId, body.Quantity), ct))).WithName("UpdateCartItem");
        cart.MapDelete("/items/{productId:guid}", async (Guid productId, ISender s, CancellationToken ct) =>
            TypedResults.Ok(await s.Send(new RemoveCartItemCommand(productId), ct))).WithName("RemoveCartItem");

        var orders = api.MapGroup("/orders").WithTags("Orders").RequireAuthorization("Customer");
        orders.MapPost("", async (PlaceOrderCommand body, ISender s, CancellationToken ct) =>
        {
            var created = await s.Send(body, ct);
            return TypedResults.Created($"/api/v1/orders/{created.Id}", created);
        }).WithName("PlaceOrder");
        orders.MapGet("", async (int? page, int? pageSize, ISender s, CancellationToken ct) =>
            TypedResults.Ok(await s.Send(new GetMyOrdersQuery(page ?? 1, pageSize ?? 10), ct))).WithName("GetMyOrders");
        orders.MapGet("/{id:guid}", async (Guid id, ISender s, CancellationToken ct) =>
            TypedResults.Ok(await s.Send(new GetMyOrderQuery(id), ct))).WithName("GetMyOrder");
        orders.MapPost("/{id:guid}/cancel", async (Guid id, ISender s, CancellationToken ct) =>
        {
            await s.Send(new CancelMyOrderCommand(id), ct);
            return TypedResults.NoContent();
        }).WithName("CancelMyOrder");
    }
}
