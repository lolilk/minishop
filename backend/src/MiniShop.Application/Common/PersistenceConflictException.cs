namespace MiniShop.Application.Common;

/// <summary>Loại ràng buộc DB bị vi phạm khi lưu.</summary>
public enum PersistenceConflictKind
{
    /// <summary>Trùng unique index/constraint.</summary>
    UniqueViolation,

    /// <summary>Vi phạm khoá ngoại (xoá bản ghi còn được tham chiếu, hoặc tham chiếu bản ghi không còn).</summary>
    ForeignKeyViolation,
}

/// <summary>
/// <see cref="Abstractions.IUnitOfWork.SaveChangesAsync"/> bị DB từ chối vì ràng buộc — thường là hai request chạy đua
/// cùng vượt qua bước kiểm tra trước của handler. Infrastructure dịch lỗi của provider sang exception này để
/// Application không phụ thuộc Npgsql; handler bắt và đổi thành lỗi nghiệp vụ có <c>code</c> riêng. Không ai bắt thì
/// Api trả 409 chung.
/// </summary>
public sealed class PersistenceConflictException(PersistenceConflictKind kind, string? constraintName, Exception innerException)
    : Exception($"Database rejected the change ({kind}, constraint '{constraintName}').", innerException)
{
    public PersistenceConflictKind Kind { get; } = kind;

    public string? ConstraintName { get; } = constraintName;
}
