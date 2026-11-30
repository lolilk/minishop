using FluentValidation;
using Mediator;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;
using MiniShop.Domain.Catalog;
using MiniShop.Domain.ValueObjects;

namespace MiniShop.Application.Features.Catalog.Commands;

/// <summary>
/// F16 — Admin tạo sản phẩm (mặc định đang hiện). Danh mục không tồn tại → 400 <c>errors.categoryId</c>. Ảnh tải lên
/// riêng sau khi tạo (<see cref="UploadProductImageCommand"/>).
/// </summary>
public sealed record CreateProductCommand(
    string Name,
    string? Description,
    decimal Price,
    Guid CategoryId,
    bool IsVisible = true) : ICommand<AdminProductDto>;

public sealed class CreateProductCommandValidator : AbstractValidator<CreateProductCommand>
{
    public CreateProductCommandValidator()
    {
        RuleFor(x => x.Name).ValidProductName();
        RuleFor(x => x.Description).ValidProductDescription();
        RuleFor(x => x.Price).ValidProductPrice();
        RuleFor(x => x.CategoryId).ValidCategoryId();
    }
}

public sealed class CreateProductCommandHandler(
    IProductRepository products,
    ICategoryRepository categories,
    IAdminCatalogQueries adminCatalog,
    IUnitOfWork unitOfWork,
    ICatalogCacheInvalidator catalogCache) : ICommandHandler<CreateProductCommand, AdminProductDto>
{
    public async ValueTask<AdminProductDto> Handle(CreateProductCommand command, CancellationToken cancellationToken)
    {
        if (!await categories.ExistsAsync(command.CategoryId, cancellationToken))
        {
            throw ProductErrors.CategoryNotFound();
        }

        var product = Product.Create(
            command.Name, command.Description, Money.Vnd(command.Price), command.CategoryId, command.IsVisible);
        products.Add(product);
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (PersistenceConflictException conflict) when (conflict.Kind == PersistenceConflictKind.ForeignKeyViolation)
        {
            // Danh mục bị xoá ngay sau bước kiểm tra: FK chặn, trả cùng lỗi thay vì 500.
            throw ProductErrors.CategoryNotFound();
        }

        // Sau commit: sản phẩm mới có thể vào mọi trang danh sách public.
        await catalogCache.InvalidateProductAsync(product.Id, cancellationToken);

        // Đọc lại để có tên danh mục + version (xmin do DB cấp).
        return await adminCatalog.GetProductAsync(product.Id, cancellationToken)
            ?? throw new NotFoundException("Product", product.Id);
    }
}
