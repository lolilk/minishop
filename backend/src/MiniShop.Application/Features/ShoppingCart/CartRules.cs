using FluentValidation;
using MiniShop.Application.Abstractions;

namespace MiniShop.Application.Features.ShoppingCart;

/// <summary>Giới hạn của giỏ hàng — chặn nhập nhầm và chặn một tài khoản làm phình Redis.</summary>
public static class CartRules
{
    /// <summary>Số lượng tối đa của một dòng.</summary>
    public const int MaxQuantityPerLine = 99;

    /// <summary>Số sản phẩm khác nhau tối đa trong một giỏ.</summary>
    public const int MaxLines = 50;

    public static CartLimits Limits { get; } = new(MaxQuantityPerLine, MaxLines);

    public static IRuleBuilderOptions<T, Guid> ValidCartProductId<T>(this IRuleBuilder<T, Guid> rule) =>
        rule.NotEqual(Guid.Empty).WithMessage("Sản phẩm không hợp lệ.");

    public static IRuleBuilderOptions<T, int> ValidCartQuantity<T>(this IRuleBuilder<T, int> rule) =>
        rule.InclusiveBetween(1, MaxQuantityPerLine).WithMessage($"Số lượng phải từ 1 đến {MaxQuantityPerLine}.");
}
