using FluentValidation;
using Mediator;
using Microsoft.Extensions.Logging;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;
using MiniShop.Domain.Common;
using MiniShop.Domain.Ordering;
using MiniShop.Domain.ValueObjects;

namespace MiniShop.Application.Features.Orders.Commands;

/// <summary>
/// F10 — Đặt hàng COD từ giỏ hiện tại của người dùng đang đăng nhập. Chủ đơn lấy từ JWT (<see cref="ICurrentUser"/>),
/// không bao giờ từ body. Tên + giá của từng dòng chụp từ DB lúc đặt (Quy tắc 1); sản phẩm ẩn/xoá chặn cả đơn (Quy tắc 3).
/// </summary>
/// <param name="Name">Họ tên người nhận.</param>
/// <param name="Phone">Số di động Việt Nam (chấp nhận 0…, +84…, có khoảng trắng/dấu chấm/gạch).</param>
/// <param name="Address">Địa chỉ giao hàng.</param>
public sealed record PlaceOrderCommand(string Name, string Phone, string Address) : ICommand<PlaceOrderResult>
{
    public const int AddressMinLength = 5;

    // Không in thông tin giao hàng (dữ liệu cá nhân) nếu record bị log.
    public override string ToString() => nameof(PlaceOrderCommand);
}

/// <summary>Đơn vừa tạo.</summary>
/// <param name="OrderId">Mã đơn (dùng cho <c>GET /api/v1/orders/mine/{id}</c>).</param>
/// <param name="Status">Luôn <c>New</c>.</param>
/// <param name="Total">Tổng tiền (VND) theo giá đã chốt.</param>
/// <param name="ItemCount">Số dòng của đơn.</param>
/// <param name="CreatedAt">Thời điểm đặt.</param>
public sealed record PlaceOrderResult(Guid OrderId, OrderStatus Status, decimal Total, int ItemCount, DateTimeOffset CreatedAt);

public sealed class PlaceOrderCommandValidator : AbstractValidator<PlaceOrderCommand>
{
    public PlaceOrderCommandValidator()
    {
        RuleFor(x => x.Name)
            .Must(name => !string.IsNullOrWhiteSpace(name)).WithMessage("Vui lòng nhập họ tên người nhận.")
            .Must(name => name is null || name.Trim().Length <= ShippingInfo.RecipientNameMaxLength)
            .WithMessage($"Họ tên tối đa {ShippingInfo.RecipientNameMaxLength} ký tự.");

        RuleFor(x => x.Phone)
            .Must(phone => !string.IsNullOrWhiteSpace(phone)).WithMessage("Vui lòng nhập số điện thoại.")
            .Must(phone => string.IsNullOrWhiteSpace(phone) || VietnamesePhoneNumber.TryNormalize(phone, out _))
            .WithMessage(VietnamesePhoneNumber.InvalidMessage);

        RuleFor(x => x.Address)
            .Must(address => !string.IsNullOrWhiteSpace(address)).WithMessage("Vui lòng nhập địa chỉ giao hàng.")
            .Must(address => string.IsNullOrWhiteSpace(address) || address.Trim().Length >= PlaceOrderCommand.AddressMinLength)
            .WithMessage($"Địa chỉ tối thiểu {PlaceOrderCommand.AddressMinLength} ký tự.")
            .Must(address => address is null || address.Trim().Length <= ShippingInfo.AddressMaxLength)
            .WithMessage($"Địa chỉ tối đa {ShippingInfo.AddressMaxLength} ký tự.");
    }
}

/// <remarks>
/// Thứ tự là cố ý:
/// <list type="number">
/// <item>Khoá "đang đặt hàng" trong Redis: request thứ hai khi bấm hai lần nhận 409 thay vì tạo đơn trùng.</item>
/// <item>Đọc giỏ (Redis) → tải sản phẩm HIỆN HÀNH từ DB (không qua cache) → <see cref="Order.Create"/>.</item>
/// <item>MỘT <see cref="IUnitOfWork.SaveChangesAsync"/> = một transaction cho Order + OrderItems.</item>
/// <item>Chỉ SAU commit mới bỏ khỏi giỏ đúng phần đã đặt (<see cref="ICartStore.RemoveOrderedAsync"/>, không xoá cả
/// giỏ: khoá chỉ chặn lần đặt thứ hai, tab khác vẫn thêm/sửa giỏ được giữa lúc đọc giỏ và lúc xoá — dòng đó không được
/// mất). Lỗi thì log, đơn vẫn thành công (xoá trước mà DB lỗi thì khách mất giỏ).</item>
/// </list>
/// </remarks>
public sealed partial class PlaceOrderCommandHandler(
    ICurrentUser currentUser,
    ICartStore cartStore,
    IProductRepository products,
    IOrderRepository orders,
    IUnitOfWork unitOfWork,
    ILogger<PlaceOrderCommandHandler> logger) : ICommandHandler<PlaceOrderCommand, PlaceOrderResult>
{
    /// <summary>Đủ dài cho một lần đặt hàng bình thường; request chết giữa chừng thì sau ngần ấy khách đặt lại được.</summary>
    public static readonly TimeSpan CheckoutLockDuration = TimeSpan.FromSeconds(30);

    public async ValueTask<PlaceOrderResult> Handle(PlaceOrderCommand command, CancellationToken cancellationToken)
    {
        var customerId = currentUser.RequireUserId();
        var lockToken = await cartStore.TryLockCheckoutAsync(customerId, CheckoutLockDuration, cancellationToken)
            ?? throw OrderErrors.CheckoutInProgress();
        try
        {
            var order = await CreateOrderAsync(customerId, command, cancellationToken);
            orders.Add(order);
            await unitOfWork.SaveChangesAsync(cancellationToken);

            // Đơn đã commit: kể cả client vừa ngắt kết nối vẫn phải bỏ phần đã đặt khỏi giỏ → không truyền token của request.
            await RemoveOrderedFromCartAsync(customerId, order);

            return new PlaceOrderResult(order.Id, order.Status, order.Total.Amount, order.Items.Count, order.CreatedAt);
        }
        finally
        {
            await UnlockAsync(customerId, lockToken);
        }
    }

    private async Task<Order> CreateOrderAsync(Guid customerId, PlaceOrderCommand command, CancellationToken cancellationToken)
    {
        var cart = await cartStore.GetAsync(customerId, cancellationToken);
        if (cart.Items.Count == 0)
        {
            throw OrderErrors.EmptyCart();
        }

        // Sản phẩm đã xoá mềm vắng mặt trong kết quả (query filter); sản phẩm đang ẩn có mặt và bị Order.Create chặn.
        var current = (await products.GetByIdsAsync([.. cart.Items.Select(i => i.ProductId)], cancellationToken))
            .ToDictionary(p => p.Id);
        if (cart.Items.Any(line => !current.ContainsKey(line.ProductId)))
        {
            throw OrderErrors.ProductUnavailable();
        }

        var shipping = ShippingInfo.Create(
            command.Name.Trim(), VietnamesePhoneNumber.Normalize(command.Phone), command.Address.Trim());
        var lines = cart.Items.Select(line => OrderLine.From(current[line.ProductId], line.Quantity)).ToList();

        try
        {
            return Order.Create(customerId, shipping, lines);
        }
        catch (DomainException ex) when (ex.Code == OrderErrors.ProductUnavailableCode)
        {
            // Cùng code, message tiếng Việt cho khách thay cho message kỹ thuật của Domain.
            throw OrderErrors.ProductUnavailable(ex);
        }
    }

    private async Task RemoveOrderedFromCartAsync(Guid customerId, Order order)
    {
        try
        {
            var ordered = order.Items
                .GroupBy(i => i.ProductId)
                .ToDictionary(g => g.Key, g => g.Sum(i => i.Quantity));
            await cartStore.RemoveOrderedAsync(customerId, ordered, CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogCartNotCleared(logger, ex, order.Id, customerId);
        }
    }

    private async Task UnlockAsync(Guid customerId, string lockToken)
    {
        try
        {
            await cartStore.UnlockCheckoutAsync(customerId, lockToken, CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Khoá tự hết hạn sau CheckoutLockDuration; không làm hỏng kết quả (hay che lỗi gốc) của request.
            LogUnlockFailed(logger, ex, customerId);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Order {OrderId} placed but the ordered lines could not be removed from the cart of customer {CustomerId}")]
    private static partial void LogCartNotCleared(ILogger logger, Exception exception, Guid orderId, Guid customerId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not release the checkout lock of customer {CustomerId}")]
    private static partial void LogUnlockFailed(ILogger logger, Exception exception, Guid customerId);
}
