namespace MiniShop.Application.Abstractions;

/// <summary>
/// Ranh giới transaction của một use case: một lần gọi = một transaction (aggregate + entity con
/// được ghi cùng nhau). Audit field được điền tự động lúc lưu.
/// </summary>
public interface IUnitOfWork
{
    /// <summary>Lưu mọi thay đổi đang track. Trả về số dòng bị ảnh hưởng.</summary>
    Task<int> SaveChangesAsync(CancellationToken cancellationToken);
}
