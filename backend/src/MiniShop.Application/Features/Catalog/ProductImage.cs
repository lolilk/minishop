namespace MiniShop.Application.Features.Catalog;

/// <summary>
/// Quy tắc ảnh sản phẩm (F16): dung lượng tối đa, nhận diện định dạng bằng magic bytes (KHÔNG tin đuôi file hay
/// Content-Type client gửi), và cách đổi đường dẫn lưu trữ của <see cref="Abstractions.IFileStorage"/> thành URL tĩnh.
/// </summary>
public static class ProductImage
{
    /// <summary>Dung lượng tối đa: 2 MB.</summary>
    public const long MaxBytes = 2 * 1024 * 1024;

    /// <summary>Số byte đầu file cần đọc để nhận diện (WebP cần 12: <c>RIFF</c> + 4 byte kích thước + <c>WEBP</c>).</summary>
    public const int SignatureLength = 12;

    /// <summary>Thư mục con trong kho file.</summary>
    public const string StorageFolder = "products";

    /// <summary>
    /// Tiền tố URL tĩnh của kho file. Api phục vụ thư mục gốc của kho tại đúng đường dẫn này; DB lưu URL đầy đủ
    /// (<c>/uploads/products/….webp</c>) nên FE dùng thẳng làm <c>src</c>.
    /// </summary>
    public const string PublicPathPrefix = "/uploads";

    private static ReadOnlySpan<byte> Jpeg => [0xFF, 0xD8, 0xFF];

    private static ReadOnlySpan<byte> Png => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static ReadOnlySpan<byte> Riff => "RIFF"u8;

    private static ReadOnlySpan<byte> WebP => "WEBP"u8;

    /// <summary>
    /// Đuôi file (<c>.jpg</c>, <c>.png</c>, <c>.webp</c>) suy từ chữ ký đầu file; <c>null</c> nếu không phải JPEG/PNG/WebP
    /// (gồm SVG — có thể chứa script — GIF, file thực thi đổi đuôi…).
    /// </summary>
    public static string? DetectExtension(ReadOnlySpan<byte> header)
    {
        if (header.StartsWith(Jpeg))
        {
            return ".jpg";
        }

        if (header.StartsWith(Png))
        {
            return ".png";
        }

        return header.Length >= SignatureLength && header.StartsWith(Riff) && header[8..12].SequenceEqual(WebP)
            ? ".webp"
            : null;
    }

    /// <summary><c>products/abc.webp</c> → <c>/uploads/products/abc.webp</c>.</summary>
    public static string ToPublicUrl(string storagePath) => $"{PublicPathPrefix}/{storagePath}";

    /// <summary>
    /// Ngược lại của <see cref="ToPublicUrl"/>; <c>null</c> nếu URL không trỏ vào kho file (vd. ảnh ngoài) — khi đó
    /// không có file nào để xoá.
    /// </summary>
    public static string? ToStoragePath(string? publicUrl) =>
        publicUrl is not null && publicUrl.StartsWith(PublicPathPrefix + "/", StringComparison.Ordinal)
            ? publicUrl[(PublicPathPrefix.Length + 1)..]
            : null;
}
