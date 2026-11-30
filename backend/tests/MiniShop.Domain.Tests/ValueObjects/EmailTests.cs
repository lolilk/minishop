using MiniShop.Domain.Common;
using MiniShop.Domain.ValueObjects;

namespace MiniShop.Domain.Tests.ValueObjects;

public sealed class EmailTests
{
    [Theory]
    [InlineData("an@minishop.vn", "an@minishop.vn")]
    [InlineData("  An.Nguyen@MiniShop.VN  ", "an.nguyen@minishop.vn")]
    [InlineData("a+tag@sub.example.com", "a+tag@sub.example.com")]
    public void Create_with_valid_email_normalizes_to_trimmed_lowercase(string raw, string expected)
    {
        Email.Create(raw).Value.ShouldBe(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("no-at-sign.vn")]
    [InlineData("@minishop.vn")]
    [InlineData("an@")]
    [InlineData("an@@minishop.vn")]
    [InlineData("an@b@minishop.vn")]
    [InlineData("an@localhost")]
    [InlineData("an@.minishop.vn")]
    [InlineData("an@minishop.vn.")]
    [InlineData("an@minishop..vn")]
    [InlineData("an nguyen@minishop.vn")]
    public void Create_with_invalid_email_throws(string? raw)
    {
        Should.Throw<DomainException>(() => Email.Create(raw)).Code.ShouldBe("email.invalid");
    }

    [Fact]
    public void Create_with_too_long_email_throws()
    {
        var raw = new string('a', Email.MaxLength) + "@minishop.vn";

        Should.Throw<DomainException>(() => Email.Create(raw)).Code.ShouldBe("email.invalid");
    }

    [Fact]
    public void Emails_differing_only_by_case_are_equal()
    {
        Email.Create("AN@MINISHOP.VN").ShouldBe(Email.Create("an@minishop.vn"));
    }
}
