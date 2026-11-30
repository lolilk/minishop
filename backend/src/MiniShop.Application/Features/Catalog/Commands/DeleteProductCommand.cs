using FluentValidation;
using Mediator;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;

namespace MiniShop.Application.Features.Catalog.Commands;

/// <summary>
/// F16 — Admin xoá sản phẩm: xoá MỀM (giữ bản ghi cho lịch sử; đơn cũ đã có snapshot tên + giá). Sau khi xoá, sản phẩm
/// không còn ở cả trang khách lẫn khu quản trị, và mọi thao tác tiếp theo trên nó trả 404. Ảnh giữ nguyên trên đĩa.
/// </summary>
public sealed record DeleteProductCommand(Guid Id) : ICommand;

public sealed class DeleteProductCommandValidator : AbstractValidator<DeleteProductCommand>
{
    public DeleteProductCommandValidator() =>
        RuleFor(x => x.Id).NotEqual(Guid.Empty).WithMessage("Sản phẩm không hợp lệ.");
}

public sealed class DeleteProductCommandHandler(
    IProductRepository products,
    IUnitOfWork unitOfWork,
    ICatalogCacheInvalidator catalogCache) : ICommandHandler<DeleteProductCommand>
{
    public async ValueTask<Unit> Handle(DeleteProductCommand command, CancellationToken cancellationToken)
    {
        var product = await products.GetByIdAsync(command.Id, cancellationToken)
            ?? throw new NotFoundException("Product", command.Id);

        product.Delete();
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await catalogCache.InvalidateProductAsync(product.Id, cancellationToken);
        return Unit.Value;
    }
}
