using MiniShop.Application.Abstractions;

namespace MiniShop.Application.Features.ShoppingCart;

/// <summary>Ghép giỏ trong kho (productId → quantity) với sản phẩm HIỆN HÀNH trong DB thành <see cref="CartDto"/>.</summary>
public static class CartView
{
    /// <summary>Tên hiển thị cho dòng mà sản phẩm không còn trong DB (hệ thống chỉ xoá mềm nên thực tế hiếm khi gặp).</summary>
    public const string MissingProductName = "Sản phẩm không còn tồn tại";

    public static async Task<CartDto> LoadAsync(
        ICartStore store,
        ICartQueries queries,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var cart = await store.GetAsync(userId, cancellationToken);
        if (cart.Items.Count == 0)
        {
            return CartDto.Empty;
        }

        var products = (await queries.GetProductsAsync([.. cart.Items.Select(i => i.ProductId)], cancellationToken))
            .ToDictionary(p => p.Id);

        // Giữ thứ tự của kho (Redis trả theo thứ tự thêm vào với giỏ nhỏ) — không phải cam kết của contract.
        var items = cart.Items.Select(line => products.TryGetValue(line.ProductId, out var product)
                ? new CartItemDto(
                    line.ProductId, product.Name, product.Price, product.ImageUrl, line.Quantity,
                    product.Price * line.Quantity, Unavailable: !product.IsAvailable)
                : new CartItemDto(line.ProductId, MissingProductName, 0m, null, line.Quantity, 0m, Unavailable: true))
            .ToList();

        return new CartDto(
            items,
            items.Sum(i => i.Quantity),
            items.Where(i => !i.Unavailable).Sum(i => i.LineTotal),
            items.Exists(i => i.Unavailable));
    }
}
