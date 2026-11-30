using FluentValidation;
using MiniShop.Domain.Catalog;

namespace MiniShop.Application.Features.Catalog.Commands;

/// <summary>Quy tắc hình dạng của tên danh mục, dùng chung cho validator tạo và sửa (giới hạn lấy từ Domain).</summary>
internal static class CategoryNameRules
{
    public static IRuleBuilderOptions<T, string> ValidCategoryName<T>(this IRuleBuilder<T, string> rule) => rule
        .Must(name => !string.IsNullOrWhiteSpace(name))
        .WithMessage("Vui lòng nhập tên danh mục.")
        .Must(name => name is null || name.Trim().Length <= Category.NameMaxLength)
        .WithMessage($"Tên danh mục tối đa {Category.NameMaxLength} ký tự.");
}
