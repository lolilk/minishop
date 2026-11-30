namespace MiniShop.Infrastructure.Files;

public sealed class FileStorageOptions
{
    public const string SectionName = "FileStorage";

    /// <summary>
    /// Thư mục gốc lưu file. Đường dẫn tương đối được tính từ thư mục làm việc của tiến trình;
    /// trong container nên trỏ vào volume (vd <c>/app/uploads</c>).
    /// </summary>
    public string RootPath { get; set; } = "uploads";

    /// <summary>
    /// <see cref="RootPath"/> tuyệt đối, không có dấu phân cách cuối. Kho file và phần phục vụ file tĩnh (Api) cùng dùng
    /// để chắc chắn trỏ vào một thư mục.
    /// </summary>
    public string GetFullRootPath() => Path.TrimEndingDirectorySeparator(Path.GetFullPath(RootPath));
}
