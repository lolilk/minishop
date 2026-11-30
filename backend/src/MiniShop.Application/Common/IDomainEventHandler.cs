using MiniShop.Domain.Common;

namespace MiniShop.Application.Common;

/// <summary>
/// Phản ứng với một domain event SAU khi thay đổi sinh ra nó đã commit (skill ARCH §5.5). Implementation nằm ở
/// Application (hoặc Api cho việc đẩy realtime), được <c>AddApplication()</c> tự đăng ký; Infrastructure dispatch từ
/// <c>IUnitOfWork.SaveChangesAsync</c>.
/// </summary>
/// <remarks>
/// Handler chạy khi dữ liệu đã nằm trong DB: lỗi ở đây được ghi log và KHÔNG làm request thất bại (nếu trả 500, client
/// sẽ thử lại và tạo đơn trùng). Việc bắt buộc phải xảy ra cùng transaction thì làm trong command handler, không ở đây.
/// </remarks>
[System.Diagnostics.CodeAnalysis.SuppressMessage(
    "Naming", "CA1711:Identifiers should not have incorrect suffix",
    Justification = "Tên theo skill ARCH §5.5; đây không phải delegate sự kiện .NET mà là handler của domain event.")]
public interface IDomainEventHandler<in TEvent>
    where TEvent : IDomainEvent
{
    ValueTask HandleAsync(TEvent domainEvent, CancellationToken cancellationToken);
}
