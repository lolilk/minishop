using FluentValidation;
using Mediator;
using MiniShop.Application.Features.Auth.Commands;
using MiniShop.Application.Features.Orders.Commands;
using MiniShop.Application.Features.ShoppingCart.Commands;

namespace MiniShop.Api.IntegrationTests.Architecture;

/// <summary>
/// BE#10 — mọi command của Application có FluentValidation validator (chạy qua <c>ValidationBehavior</c>). Ngoại lệ phải
/// được liệt kê ở đây VÀ ghi lý do bằng <c>&lt;remarks&gt;</c> ngay trên command.
/// </summary>
public sealed class CommandValidationTests
{
    /// <summary>Command cố ý không có validator (không mang input người dùng, hoặc thiếu input là 401 chứ không phải 400).</summary>
    private static readonly Type[] _exempt =
    [
        typeof(ClearCartCommand),     // chủ giỏ lấy từ JWT, không có trường nào để kiểm
        typeof(LogoutCommand),        // token từ cookie; thiếu/lạ vẫn đăng xuất thành công
        typeof(RefreshTokenCommand),  // thiếu cookie là 401, không phải 400
    ];

    [Fact]
    public void Every_command_has_a_validator_unless_explicitly_exempt()
    {
        var types = Application.AssemblyReference.Assembly.GetTypes();
        var validated = types
            .SelectMany(t => t.GetInterfaces())
            .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IValidator<>))
            .Select(i => i.GetGenericArguments()[0])
            .ToHashSet();

        var commands = types
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IBaseCommand).IsAssignableFrom(t))
            .ToList();
        commands.ShouldContain(typeof(PlaceOrderCommand)); // quét thực sự thấy command, test không xanh "rỗng"
        commands.ShouldContain(typeof(ClearCartCommand));

        commands.Where(t => !validated.Contains(t) && !_exempt.Contains(t)).Select(t => t.Name).ShouldBeEmpty();
    }

    [Fact]
    public void Exempt_commands_really_have_no_validator()
    {
        // Thêm validator cho một command trong danh sách ngoại lệ thì phải bỏ nó khỏi danh sách (giữ danh sách trung thực).
        var validated = Application.AssemblyReference.Assembly.GetTypes()
            .SelectMany(t => t.GetInterfaces())
            .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IValidator<>))
            .Select(i => i.GetGenericArguments()[0]);

        validated.Intersect(_exempt).ShouldBeEmpty();
    }
}
