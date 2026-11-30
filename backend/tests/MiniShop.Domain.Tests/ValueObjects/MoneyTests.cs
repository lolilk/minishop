using System.Globalization;
using MiniShop.Domain.Common;
using MiniShop.Domain.ValueObjects;

namespace MiniShop.Domain.Tests.ValueObjects;

public sealed class MoneyTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(150_000)]
    public void Vnd_with_non_negative_whole_amount_keeps_amount(int amount)
    {
        Money.Vnd(amount).Amount.ShouldBe(amount);
    }

    [Theory]
    [InlineData("100.4", 100)]
    [InlineData("100.5", 101)]
    [InlineData("99999.49", 99999)]
    public void Vnd_rounds_fraction_to_nearest_dong(string raw, int expected)
    {
        var amount = decimal.Parse(raw, CultureInfo.InvariantCulture);

        Money.Vnd(amount).Amount.ShouldBe(expected);
    }

    [Theory]
    [InlineData("-0.4")]
    [InlineData("-1")]
    [InlineData("-150000")]
    public void Vnd_with_negative_amount_throws(string raw)
    {
        var amount = decimal.Parse(raw, CultureInfo.InvariantCulture);

        Should.Throw<DomainException>(() => Money.Vnd(amount)).Code.ShouldBe("money.negative");
    }

    [Fact]
    public void Same_amount_is_equal_by_value()
    {
        Money.Vnd(1_000m).ShouldBe(Money.Vnd(1_000.00m));
    }

    [Fact]
    public void Add_returns_sum()
    {
        Money.Vnd(100_000).Add(Money.Vnd(25_000)).ShouldBe(Money.Vnd(125_000));
    }

    [Fact]
    public void Multiply_by_positive_quantity_returns_product()
    {
        Money.Vnd(100_000).Multiply(3).ShouldBe(Money.Vnd(300_000));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-2)]
    public void Multiply_by_non_positive_quantity_throws(int quantity)
    {
        Should.Throw<DomainException>(() => Money.Vnd(100).Multiply(quantity)).Code.ShouldBe("money.invalid_quantity");
    }

    [Fact]
    public void Zero_has_zero_amount()
    {
        Money.Zero.Amount.ShouldBe(0m);
    }
}
