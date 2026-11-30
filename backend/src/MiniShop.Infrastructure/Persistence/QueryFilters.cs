namespace MiniShop.Infrastructure.Persistence;

/// <summary>
/// Tên các named query filter (EF Core 10). Tắt có chọn lọc:
/// <c>db.Products.IgnoreQueryFilters([QueryFilters.SoftDelete])</c>.
/// </summary>
public static class QueryFilters
{
    public const string SoftDelete = "SoftDelete";
}
