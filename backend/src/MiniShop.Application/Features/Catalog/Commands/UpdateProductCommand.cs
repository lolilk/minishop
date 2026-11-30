using FluentValidation;
using Mediator;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;
using MiniShop.Domain.ValueObjects;

namespace MiniShop.Application.Features.Catalog.Commands;

/// <summary>
/// F16 — Admin sửa tên, mô tả, giá, danh mục. Optimistic concurrency: <see cref="Version"/> là version client đọc ở
/// lần GET trước; người khác đã ghi sản phẩm sau đó → 409 <c>concurrency_conflict</c> (không ghi đè âm thầm).
/// Không có / đã xoá → 404; danh mục không tồn tại → 400 <c>errors.categoryId</c>. Đơn đã đặt giữ giá cũ (Quy tắc 1).
/// </summary>
public sealed record UpdateProductCommand(
    Guid Id,
    string Name,
    string? Description,
    decimal Price,
    Guid CategoryId,
    uint Version) : ICommand<AdminProductDto>;

public sealed class UpdateProductCommandValidator : AbstractValidator<UpdateProductCommand>
{
    public UpdateProductCommandValidator()
    {
        RuleFor(x => x.Id).NotEqual(Guid.Empty).WithMessage("Sản phẩm không hợp lệ.");
        RuleFor(x => x.Name).ValidProductName();
        RuleFor(x => x.Description).ValidProductDescription();
        RuleFor(x => x.Price).ValidProductPrice();
        RuleFor(x => x.CategoryId).ValidCategoryId();
    }
}

public sealed class UpdateProductCommandHandler(
    IProductRepository products,
    ICategoryRepository categories,
    IAdminCatalogQueries adminCatalog,
    IUnitOfWork unitOfWork,
    ICatalogCacheInvalidator catalogCache) : ICommandHandler<UpdateProductCommand, AdminProductDto>
{
    public async ValueTask<AdminProductDto> Handle(UpdateProductCommand command, CancellationToken cancellationToken)
    {
        var product = await products.GetByIdAsync(command.Id, cancellationToken)
            ?? throw new NotFoundException("Product", command.Id);

        if (command.CategoryId != product.CategoryId
            && !await categories.ExistsAsync(command.CategoryId, cancellationToken))
        {
            throw ProductErrors.CategoryNotFound();
        }

        products.SetExpectedVersion(product, command.Version);
        product.Update(command.Name, command.Description, Money.Vnd(command.Price), command.CategoryId);
        try
        {
            // UPDATE … WHERE id = @id AND xmin = @version: 0 dòng → DbUpdateConcurrencyException → 409.
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (PersistenceConflictException conflict) when (conflict.Kind == PersistenceConflictKind.ForeignKeyViolation)
        {
            throw ProductErrors.CategoryNotFound();
        }

        await catalogCache.InvalidateProductAsync(product.Id, cancellationToken);

        return await adminCatalog.GetProductAsync(product.Id, cancellationToken)
            ?? throw new NotFoundException("Product", product.Id);
    }
}
