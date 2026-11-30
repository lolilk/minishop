using MiniShop.Domain.Ordering;

namespace MiniShop.Application.Features.Orders;

/// <summary>
/// Một dòng trong bảng đơn hàng của admin. Cờ <c>canX</c> tính từ <see cref="OrderTransitions"/> (Domain) để FE chỉ hiện
/// nút hợp lệ; server vẫn tự kiểm tra lại khi admin bấm (sai luồng → 409).
/// </summary>
/// <param name="Id">Mã đơn.</param>
/// <param name="Status">New | Confirmed | Completed | Cancelled.</param>
/// <param name="Total">Tổng tiền (VND) theo giá đã chốt lúc đặt.</param>
/// <param name="ItemCount">Số dòng sản phẩm.</param>
/// <param name="CreatedAt">Thời điểm đặt.</param>
/// <param name="CustomerName">Họ tên tài khoản đặt đơn.</param>
/// <param name="CustomerEmail">Email tài khoản đặt đơn.</param>
/// <param name="CanConfirm">Admin xác nhận được không (chỉ khi <c>New</c>).</param>
/// <param name="CanComplete">Admin hoàn thành được không (chỉ khi <c>Confirmed</c>).</param>
/// <param name="CanCancel">Admin huỷ được không (chỉ khi <c>New</c>).</param>
public sealed record AdminOrderSummaryDto(
    Guid Id,
    OrderStatus Status,
    decimal Total,
    int ItemCount,
    DateTimeOffset CreatedAt,
    string CustomerName,
    string CustomerEmail,
    bool CanConfirm,
    bool CanComplete,
    bool CanCancel);

/// <summary>Chi tiết đơn cho admin. Tên + giá từng dòng là snapshot lúc đặt (Quy tắc 1).</summary>
/// <param name="Id">Mã đơn.</param>
/// <param name="Status">New | Confirmed | Completed | Cancelled.</param>
/// <param name="Total">Tổng tiền (VND) theo giá đã chốt.</param>
/// <param name="CreatedAt">Thời điểm đặt.</param>
/// <param name="UpdatedAt">Lần đổi trạng thái gần nhất (null nếu chưa đổi).</param>
/// <param name="Customer">Tài khoản đặt đơn.</param>
/// <param name="Shipping">Người nhận, SĐT, địa chỉ giao hàng.</param>
/// <param name="Items">Các dòng của đơn.</param>
/// <param name="CanConfirm">Admin xác nhận được không (chỉ khi <c>New</c>).</param>
/// <param name="CanComplete">Admin hoàn thành được không (chỉ khi <c>Confirmed</c>).</param>
/// <param name="CanCancel">Admin huỷ được không (chỉ khi <c>New</c>).</param>
public sealed record AdminOrderDetailDto(
    Guid Id,
    OrderStatus Status,
    decimal Total,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt,
    OrderCustomerDto Customer,
    OrderShippingDto Shipping,
    IReadOnlyList<OrderItemDto> Items,
    bool CanConfirm,
    bool CanComplete,
    bool CanCancel);

/// <summary>Tài khoản khách đã đặt đơn (khác người nhận trong <see cref="OrderShippingDto"/>).</summary>
/// <param name="Id">Id tài khoản.</param>
/// <param name="FullName">Họ tên tài khoản.</param>
/// <param name="Email">Email đăng nhập.</param>
public sealed record OrderCustomerDto(Guid Id, string FullName, string Email);
