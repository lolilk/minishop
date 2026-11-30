using MiniShop.Domain.Common;

namespace MiniShop.Domain.ValueObjects;

/// <summary>
/// Số tiền VND: luôn ≥ 0 và là số nguyên đồng (VND không có đơn vị lẻ).
/// Giá trị lẻ được làm tròn về đồng gần nhất (0.5 làm tròn lên, <see cref="MidpointRounding.AwayFromZero"/>).
/// </summary>
public readonly record struct Money
{
    public const string Currency = "VND";

    private Money(decimal amount) => Amount = amount;

    public decimal Amount { get; }

    public static Money Zero => new(0m);

    public static Money Vnd(decimal amount)
    {
        if (amount < 0)
        {
            throw new DomainException("money.negative", "Amount must be non-negative.");
        }

        return new Money(decimal.Round(amount, 0, MidpointRounding.AwayFromZero));
    }

    public Money Add(Money other) => new(Amount + other.Amount);

    public Money Multiply(int quantity) =>
        quantity <= 0
            ? throw new DomainException("money.invalid_quantity", "Quantity must be positive.")
            : new Money(Amount * quantity);

    public override string ToString() => $"{Amount:0} {Currency}";
}
