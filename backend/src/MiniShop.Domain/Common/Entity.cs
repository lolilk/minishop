namespace MiniShop.Domain.Common;

/// <summary>Đối tượng có định danh <see cref="Id"/> (Guid v7 do Domain sinh khi tạo qua factory).</summary>
public abstract class Entity<TId>
    where TId : notnull
{
    public TId Id { get; protected set; } = default!;
}
