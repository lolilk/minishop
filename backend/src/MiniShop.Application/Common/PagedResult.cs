namespace MiniShop.Application.Common;

/// <summary>Một trang kết quả; totalPages tính từ totalCount và pageSize.</summary>
/// <param name="Items">Phần tử của trang hiện tại (rỗng khi trang vượt quá dữ liệu).</param>
/// <param name="Page">Số trang, bắt đầu từ 1.</param>
/// <param name="PageSize">Số phần tử tối đa mỗi trang.</param>
/// <param name="TotalCount">Tổng số phần tử khớp bộ lọc (mọi trang).</param>
public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    /// <summary>Tổng số trang; 0 khi không có phần tử nào.</summary>
    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}
