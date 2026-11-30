using MiniShop.Domain.Ordering;

namespace MiniShop.Application.Abstractions;

/// <summary>
/// Phía ghi của aggregate <see cref="Order"/>: nạp nguyên aggregate (kèm items) để gọi hành vi domain,
/// thêm đơn mới. Đọc danh sách/chi tiết để hiển thị đi qua query service riêng (projection), không qua đây.
/// </summary>
public interface IOrderRepository
{
    /// <summary>Đơn kèm toàn bộ <see cref="Order.Items"/>, được track để lưu thay đổi; <c>null</c> nếu không có.</summary>
    Task<Order?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Đánh dấu đơn mới để lưu ở lần <see cref="IUnitOfWork.SaveChangesAsync"/> kế tiếp.</summary>
    void Add(Order order);
}
