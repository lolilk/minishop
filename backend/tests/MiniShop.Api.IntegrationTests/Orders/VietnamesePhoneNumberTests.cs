using MiniShop.Application.Features.Orders;

namespace MiniShop.Api.IntegrationTests.Orders;

/// <summary>Chuẩn hoá + kiểm đầu số di động Việt Nam (unit test thuần, không cần container).</summary>
public sealed class VietnamesePhoneNumberTests
{
    [Theory]
    [InlineData("0901234567", "0901234567")]
    [InlineData(" 0901 234 567 ", "0901234567")]
    [InlineData("090.123.4567", "0901234567")]
    [InlineData("090-123-4567", "0901234567")]
    [InlineData("+84901234567", "0901234567")]
    [InlineData("+84 90 123 4567", "0901234567")]
    [InlineData("84901234567", "0901234567")]
    [InlineData("0321234567", "0321234567")] // Viettel 032–039
    [InlineData("0521234567", "0521234567")] // Vietnamobile 052
    [InlineData("0591234567", "0591234567")] // Gmobile 059
    [InlineData("0701234567", "0701234567")] // MobiFone 070
    [InlineData("0761234567", "0761234567")] // MobiFone 076–079
    [InlineData("0811234567", "0811234567")] // VinaPhone 081–089
    [InlineData("0891234567", "0891234567")]
    [InlineData("0991234567", "0991234567")]
    public void Valid_mobile_numbers_are_normalized_to_10_digits_starting_with_0(string raw, string expected)
    {
        VietnamesePhoneNumber.TryNormalize(raw, out var normalized).ShouldBeTrue();
        normalized.ShouldBe(expected);
        VietnamesePhoneNumber.Normalize(raw).ShouldBe(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("090123456")]         // 9 số
    [InlineData("09012345678")]       // 11 số
    [InlineData("0123456789")]        // 01x: đầu số 11 số cũ, không còn dùng
    [InlineData("0311234567")]        // 031 không phải di động
    [InlineData("0511234567")]
    [InlineData("0711234567")]
    [InlineData("0801234567")]
    [InlineData("0241234567")]        // cố định Hà Nội
    [InlineData("0281234567")]        // cố định TP.HCM
    [InlineData("+840901234567")]     // +84 rồi còn thêm số 0
    [InlineData("8490123456")]        // 84 + 8 số
    [InlineData("+14155550100")]
    [InlineData("09012a4567")]
    [InlineData("(090) 123 4567")]
    [InlineData("090 123 4567 000 000 0")] // quá 20 ký tự
    public void Invalid_numbers_are_rejected(string? raw)
    {
        VietnamesePhoneNumber.TryNormalize(raw, out var normalized).ShouldBeFalse();
        normalized.ShouldBeEmpty();
    }
}
