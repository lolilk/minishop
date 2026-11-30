using FluentValidation;
using Mediator;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;

namespace MiniShop.Application.Features.Catalog.Commands;

/// <summary>
/// F15 — Admin đổi tên danh mục. Không có → 404; trùng tên danh mục KHÁC (không phân biệt hoa thường) → 409; đổi hoa
/// thường của chính nó thì được.
/// </summary>
public sealed record UpdateCategoryCommand(Guid Id, string Name) : ICommand;

public sealed class UpdateCategoryCommandValidator : AbstractValidator<UpdateCategoryCommand>
{
    public UpdateCategoryCommandValidator()
    {
        RuleFor(x => x.Id).NotEqual(Guid.Empty).WithMessage("Danh mục không hợp lệ.");
        RuleFor(x => x.Name).ValidCategoryName();
    }
}

public sealed class UpdateCategoryCommandHandler(
    ICategoryRepository categories,
    IUnitOfWork unitOfWork,
    ICatalogCacheInvalidator catalogCache) : ICommandHandler<UpdateCategoryCommand>
{
    public async ValueTask<Unit> Handle(UpdateCategoryCommand command, CancellationToken cancellationToken)
    {
        var category = await categories.GetByIdAsync(command.Id, cancellationToken)
            ?? throw new NotFoundException("Category", command.Id);

        category.Rename(command.Name);
        if (await categories.NameExistsAsync(category.Name, excludeId: category.Id, cancellationToken))
        {
            throw CategoryErrors.NameTaken(category.Name);
        }

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (PersistenceConflictException conflict) when (conflict.Kind == PersistenceConflictKind.UniqueViolation)
        {
            throw CategoryErrors.NameTaken(category.Name);
        }

        // Tên danh mục nằm trong DTO sản phẩm public → xoá cả cache sản phẩm (InvalidateCategoriesAsync lo việc này).
        await catalogCache.InvalidateCategoriesAsync(cancellationToken);
        return Unit.Value;
    }
}
