using MiniShop.Domain.Catalog;

namespace MiniShop.Application.Abstractions;

/// <summary>
/// Phía ghi của aggregate <see cref="Product"/>. Sản phẩm đã xoá mềm không bao giờ được trả về
/// (global query filter), nên caller coi như không tồn tại (404 / không bán được — Quy tắc 3).
/// </summary>
public interface IProductRepository
{
    /// <summary>Sản phẩm chưa xoá, được track; <c>null</c> nếu không có hoặc đã xoá mềm.</summary>
    Task<Product?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Các sản phẩm chưa xoá trong <paramref name="ids"/> (dùng khi đặt hàng để chụp tên + giá hiện hành).
    /// Id không có hoặc đã xoá thì vắng mặt trong kết quả; thứ tự không đảm bảo.
    /// </summary>
    Task<IReadOnlyList<Product>> GetByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    void Add(Product product);

    /// <summary>
    /// Optimistic concurrency (F16): coi <paramref name="version"/> (giá trị client đọc được ở lần GET trước) là phiên bản
    /// gốc của <paramref name="product"/>. Lần <see cref="IUnitOfWork.SaveChangesAsync"/> tiếp theo chỉ ghi khi bản ghi
    /// trong DB vẫn đúng phiên bản đó; người khác đã sửa trước thì ném <c>DbUpdateConcurrencyException</c> → Api trả 409.
    /// </summary>
    void SetExpectedVersion(Product product, uint version);
}
