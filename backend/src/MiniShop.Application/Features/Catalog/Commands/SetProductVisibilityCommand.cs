using FluentValidation;
using Mediator;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;

namespace MiniShop.Application.Features.Catalog.Commands;

/// <summary>
/// F16 — Admin ẩn/hiện sản phẩm (Quy tắc 3: sản phẩm ẩn biến mất khỏi trang khách NGAY, chi tiết trả 404, không đặt
/// được). Idempotent: ẩn sản phẩm đang ẩn không lỗi. Không có / đã xoá → 404.
/// </summary>
public sealed record SetProductVisibilityCommand(Guid Id, bool IsVisible) : ICommand;

public sealed class SetProductVisibilityCommandValidator : AbstractValidator<SetProductVisibilityCommand>
{
    public SetProductVisibilityCommandValidator() =>
        RuleFor(x => x.Id).NotEqual(Guid.Empty).WithMessage("Sản phẩm không hợp lệ.");
}

public sealed class SetProductVisibilityCommandHandler(
    IProductRepository products,
    IUnitOfWork unitOfWork,
    ICatalogCacheInvalidator catalogCache) : ICommandHandler<SetProductVisibilityCommand>
{
    public async ValueTask<Unit> Handle(SetProductVisibilityCommand command, CancellationToken cancellationToken)
    {
        var product = await products.GetByIdAsync(command.Id, cancellationToken)
            ?? throw new NotFoundException("Product", command.Id);

        if (command.IsVisible)
        {
            product.Show();
        }
        else
        {
            product.Hide();
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        // Sau commit: quên bước này thì sản phẩm vừa ẩn vẫn nằm trong danh sách public tới khi cache hết hạn.
        await catalogCache.InvalidateProductAsync(product.Id, cancellationToken);
        return Unit.Value;
    }
}
