using MiniShop.Domain.Common;
using MiniShop.Domain.ValueObjects;

namespace MiniShop.Domain.Tests.ValueObjects;

public sealed class ShippingInfoTests
{
    [Theory]
    [InlineData("0901234567", "0901234567")]
    [InlineData("090 123 4567", "0901234567")]
    [InlineData("090.123-4567", "0901234567")]
    [InlineData("+84 901 234 567", "+84901234567")]
    public void Create_normalizes_phone(string raw, string expected)
    {
        ShippingInfo.Create("An", raw, "1 Lê Lợi").Phone.ShouldBe(expected);
    }

    [Fact]
    public void Create_trims_name_and_address()
    {
        var shipping = ShippingInfo.Create("  An  ", "0901234567", "  1 Lê Lợi  ");

        shipping.RecipientName.ShouldBe("An");
        shipping.Address.ShouldBe("1 Lê Lợi");
    }

    [Theory]
    [InlineData("", "0901234567", "1 Lê Lợi", "shipping.invalid_name")]
    [InlineData("An", "", "1 Lê Lợi", "shipping.invalid_phone")]
    [InlineData("An", "12345", "1 Lê Lợi", "shipping.invalid_phone")]
    [InlineData("An", "09012abc67", "1 Lê Lợi", "shipping.invalid_phone")]
    [InlineData("An", "0901234567", "   ", "shipping.invalid_address")]
    public void Create_with_invalid_input_throws(string name, string phone, string address, string code)
    {
        Should.Throw<DomainException>(() => ShippingInfo.Create(name, phone, address)).Code.ShouldBe(code);
    }
}
