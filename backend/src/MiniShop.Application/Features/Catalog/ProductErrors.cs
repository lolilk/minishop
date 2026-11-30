using FluentValidation;
using FluentValidation.Results;

namespace MiniShop.Application.Features.Catalog;

/// <summary>
/// Lỗi của use case sản phẩm (F16) mà validator không tự biết được (cần DB hoặc nội dung file). Trả 400 với
/// <c>errors.&lt;field&gt;</c> giống lỗi validator để FE gắn vào đúng ô của form.
/// </summary>
public static class ProductErrors
{
    public const string CategoryField = "CategoryId";
    public const string FileField = "File";

    /// <summary>Danh mục không tồn tại (hoặc vừa bị xoá giữa lúc kiểm tra và lúc lưu).</summary>
    public static ValidationException CategoryNotFound() =>
        Invalid(CategoryField, "Danh mục không tồn tại. Vui lòng chọn danh mục khác.");

    /// <summary>Nội dung file không phải JPEG/PNG/WebP, bất kể đuôi file hay Content-Type.</summary>
    public static ValidationException UnsupportedImage() =>
        Invalid(FileField, "Chỉ nhận ảnh JPEG, PNG hoặc WebP.");

    /// <summary>Đọc được nhiều hơn dung lượng khai báo (stream không khớp độ dài).</summary>
    public static ValidationException ImageTooLarge() =>
        Invalid(FileField, $"Ảnh tối đa {ProductImage.MaxBytes / (1024 * 1024)} MB.");

    private static ValidationException Invalid(string field, string message) => new([new ValidationFailure(field, message)]);
}
