namespace MiniShop.Application.Abstractions;

/// <summary>
/// Kho file (ảnh sản phẩm). Tên file do kho sinh (GUID) — không bao giờ dùng tên client gửi lên.
/// Kiểm tra dung lượng và magic bytes là việc của use case trước khi gọi kho (T3.4).
/// </summary>
public interface IFileStorage
{
    /// <summary>
    /// Lưu <paramref name="content"/> vào <paramref name="folder"/> với tên GUID + <paramref name="extension"/>.
    /// </summary>
    /// <param name="content">Nội dung file, đọc từ vị trí hiện tại tới hết.</param>
    /// <param name="folder">Một đoạn thư mục chữ thường, vd <c>products</c>.</param>
    /// <param name="extension">Đuôi file có dấu chấm, vd <c>.jpg</c>.</param>
    /// <param name="cancellationToken">Huỷ thao tác ghi.</param>
    /// <returns>Đường dẫn tương đối dùng dấu <c>/</c>, vd <c>products/0193….jpg</c>, để lưu DB và dựng URL tĩnh.</returns>
    Task<string> SaveAsync(Stream content, string folder, string extension, CancellationToken cancellationToken);

    /// <summary>Xoá file theo đường dẫn tương đối trả từ <see cref="SaveAsync"/>. Không có file thì bỏ qua.</summary>
    Task DeleteAsync(string relativePath, CancellationToken cancellationToken);
}
