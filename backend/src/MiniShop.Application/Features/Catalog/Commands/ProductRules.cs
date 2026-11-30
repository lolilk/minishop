using FluentValidation;
using MiniShop.Domain.Catalog;

namespace MiniShop.Application.Features.Catalog.Commands;

/// <summary>Quy tắc hình dạng dữ liệu sản phẩm, dùng chung cho validator tạo và sửa (giới hạn độ dài lấy từ Domain).</summary>
internal static class ProductRules
{
    /// <summary>
    /// Giá trần 1 tỷ đồng: chặn nhập nhầm thừa số 0 và giữ tổng đơn (giá × số lượng × số dòng) xa giới hạn cột
    /// <c>numeric(18,0)</c>.
    /// </summary>
    public const decimal MaxPrice = 1_000_000_000m;

    public static IRuleBuilderOptions<T, string> ValidProductName<T>(this IRuleBuilder<T, string> rule) => rule
        .Must(name => !string.IsNullOrWhiteSpace(name))
        .WithMessage("Vui lòng nhập tên sản phẩm.")
        .Must(name => name is null || name.Trim().Length <= Product.NameMaxLength)
        .WithMessage($"Tên sản phẩm tối đa {Product.NameMaxLength} ký tự.");

    public static IRuleBuilderOptions<T, string?> ValidProductDescription<T>(this IRuleBuilder<T, string?> rule) => rule
        .Must(description => description is null || description.Trim().Length <= Product.DescriptionMaxLength)
        .WithMessage($"Mô tả tối đa {Product.DescriptionMaxLength} ký tự.");

    public static IRuleBuilderOptions<T, decimal> ValidProductPrice<T>(this IRuleBuilder<T, decimal> rule) => rule
        .GreaterThan(0).WithMessage("Giá phải lớn hơn 0.")
        .LessThanOrEqualTo(MaxPrice).WithMessage("Giá tối đa 1.000.000.000 ₫.")
        .Must(price => decimal.Truncate(price) == price).WithMessage("Giá phải là số nguyên đồng (VND không có số lẻ).");

    public static IRuleBuilderOptions<T, Guid> ValidCategoryId<T>(this IRuleBuilder<T, Guid> rule) => rule
        .NotEqual(Guid.Empty).WithMessage("Vui lòng chọn danh mục.");
}
