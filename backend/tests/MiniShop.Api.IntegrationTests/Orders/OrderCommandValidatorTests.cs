using FluentValidation.Results;
using MiniShop.Application.Features.Orders.Commands;

namespace MiniShop.Api.IntegrationTests.Orders;

/// <summary>
/// BE#10 — validator của 4 command chuyển trạng thái đơn (F13 khách huỷ, F19 admin xác nhận/hoàn thành/huỷ). Unit test
/// thuần, không cần Docker: mã đơn rỗng (<see cref="Guid.Empty"/>) bị chặn trước khi chạm DB, mã hợp lệ đi qua.
/// </summary>
public sealed class OrderCommandValidatorTests
{
    public static TheoryData<string> Commands => [nameof(CancelMyOrderCommand), nameof(ConfirmOrderCommand),
        nameof(CompleteOrderCommand), nameof(CancelOrderCommand)];

    [Theory]
    [MemberData(nameof(Commands))]
    public void Empty_order_id_fails_on_id(string command)
    {
        var result = Validate(command, Guid.Empty);

        result.IsValid.ShouldBeFalse();
        var error = result.Errors.ShouldHaveSingleItem();
        error.PropertyName.ShouldBe("Id");
        error.ErrorMessage.ShouldBe("Đơn hàng không hợp lệ.");
    }

    [Theory]
    [MemberData(nameof(Commands))]
    public void Non_empty_order_id_passes(string command) =>
        Validate(command, Guid.NewGuid()).IsValid.ShouldBeTrue();

    private static ValidationResult Validate(string command, Guid id) => command switch
    {
        nameof(CancelMyOrderCommand) => new CancelMyOrderCommandValidator().Validate(new CancelMyOrderCommand(id)),
        nameof(ConfirmOrderCommand) => new ConfirmOrderCommandValidator().Validate(new ConfirmOrderCommand(id)),
        nameof(CompleteOrderCommand) => new CompleteOrderCommandValidator().Validate(new CompleteOrderCommand(id)),
        nameof(CancelOrderCommand) => new CancelOrderCommandValidator().Validate(new CancelOrderCommand(id)),
        _ => throw new ArgumentOutOfRangeException(nameof(command), command, null),
    };
}
