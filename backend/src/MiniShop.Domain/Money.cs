namespace MiniShop.Domain;

/// <summary>Lỗi vi phạm quy tắc nghiệp vụ → Api trả 409.</summary>
public sealed class DomainException(string message) : Exception(message);

/// <summary>Value object: tiền VND, không âm, so sánh theo giá trị (record).</summary>
public sealed record Money
{
    public decimal Amount { get; }

    private Money(decimal amount) => Amount = amount;

    public static Money Vnd(decimal amount) =>
        amount < 0 ? throw new DomainException("Số tiền không được âm.") : new Money(decimal.Round(amount, 0));

    public static Money operator +(Money a, Money b) => new(a.Amount + b.Amount);

    public Money Times(int quantity)
    {
        if (quantity < 0)
            throw new DomainException("Số lượng không được âm.");

        return new Money(Amount * quantity);
    }
}
