using System.Collections.Frozen;
using MiniShop.Domain.Ordering;

namespace MiniShop.Api.Presentation;

/// <summary>
/// Nguồn DUY NHẤT phía backend cho nhãn tiếng Việt của <see cref="OrderStatus"/> (vd. trong detail 409 của
/// <c>ApiExceptionHandler</c>). Đặt ở Api chứ không ở Domain: đây là chuỗi hiển thị (presentation), Domain chỉ giữ
/// quy tắc nghiệp vụ; API vẫn trả enum dạng chuỗi ("New", "Confirmed"...) cho client.
/// <para>
/// PHẢI khớp <c>ORDER_STATUS_LABEL</c> ở <c>frontend/src/features/orders/order-format.ts</c>: thêm/đổi trạng thái
/// thì sửa cả hai nơi. Test <c>OrderStatusDisplayNamesTests</c> chặn việc enum có giá trị mà thiếu nhãn.
/// </para>
/// </summary>
internal static class OrderStatusDisplayNames
{
    internal static readonly FrozenDictionary<OrderStatus, string> Labels = new Dictionary<OrderStatus, string>
    {
        [OrderStatus.New] = "Mới",
        [OrderStatus.Confirmed] = "Đã xác nhận",
        [OrderStatus.Completed] = "Hoàn thành",
        [OrderStatus.Cancelled] = "Đã huỷ",
    }.ToFrozenDictionary();

    /// <summary>Nhãn tiếng Việt; giá trị lạ (không nên xảy ra) rơi về tên enum.</summary>
    internal static string ToDisplayName(this OrderStatus status) =>
        Labels.TryGetValue(status, out var label) ? label : status.ToString();
}
