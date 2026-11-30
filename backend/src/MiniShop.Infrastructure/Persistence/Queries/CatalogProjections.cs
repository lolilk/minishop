using MiniShop.Application.Features.Catalog;
using MiniShop.Domain.Catalog;
using Riok.Mapperly.Abstractions;

namespace MiniShop.Infrastructure.Persistence.Queries;

/// <summary>Một dòng của phép join products ⋈ categories (Product không có navigation sang Category — tham chiếu bằng id).</summary>
internal sealed class ProductWithCategory
{
    public required Product Product { get; init; }

    public required string CategoryName { get; init; }
}

/// <summary>
/// Mapping entity → DTO public bằng Mapperly, dạng PROJECTION <see cref="IQueryable{T}"/>: Mapperly sinh lúc build một
/// biểu thức <c>Select(x =&gt; new Dto(...))</c> để EF Core dịch thành SQL — chỉ SELECT đúng các cột DTO cần, không
/// load entity, không track. RequiredMappingStrategy.Target: thuộc tính nào của DTO chưa có nguồn → lỗi build
/// (TreatWarningsAsErrors), còn cột không public của entity (IsVisible, IsDeleted, audit, xmin) bị bỏ có chủ đích.
/// </summary>
[Mapper(RequiredMappingStrategy = RequiredMappingStrategy.Target)]
internal static partial class CatalogProjections
{
    public static partial IQueryable<ProductSummaryDto> ProjectToSummary(this IQueryable<ProductWithCategory> query);

    public static partial IQueryable<ProductDetailDto> ProjectToDetail(this IQueryable<ProductWithCategory> query);

    public static partial IQueryable<CategoryDto> ProjectToDto(this IQueryable<Category> query);

    // Cấu hình mapping đặt trên method đối tượng; Mapperly dùng lại (inline) chúng trong projection ở trên.
    [MapNestedProperties(nameof(ProductWithCategory.Product))]
    [MapProperty([nameof(ProductWithCategory.Product), nameof(Product.Price), nameof(Product.Price.Amount)], nameof(ProductSummaryDto.Price))]
    private static partial ProductSummaryDto ToSummary(ProductWithCategory row);

    [MapNestedProperties(nameof(ProductWithCategory.Product))]
    [MapProperty([nameof(ProductWithCategory.Product), nameof(Product.Price), nameof(Product.Price.Amount)], nameof(ProductDetailDto.Price))]
    private static partial ProductDetailDto ToDetail(ProductWithCategory row);
}
