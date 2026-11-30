using FluentValidation;
using Mediator;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;
using MiniShop.Domain.Catalog;

namespace MiniShop.Application.Features.Catalog.Commands;

/// <summary>F15 — Admin tạo danh mục. Tên được trim; trùng tên (không phân biệt hoa thường) → 409.</summary>
public sealed record CreateCategoryCommand(string Name) : ICommand<AdminCategoryDto>;

public sealed class CreateCategoryCommandValidator : AbstractValidator<CreateCategoryCommand>
{
    public CreateCategoryCommandValidator() => RuleFor(x => x.Name).ValidCategoryName();
}

public sealed class CreateCategoryCommandHandler(
    ICategoryRepository categories,
    IUnitOfWork unitOfWork,
    ICatalogCacheInvalidator catalogCache) : ICommandHandler<CreateCategoryCommand, AdminCategoryDto>
{
    public async ValueTask<AdminCategoryDto> Handle(CreateCategoryCommand command, CancellationToken cancellationToken)
    {
        var category = Category.Create(command.Name);
        if (await categories.NameExistsAsync(category.Name, excludeId: null, cancellationToken))
        {
            throw CategoryErrors.NameTaken(category.Name);
        }

        categories.Add(category);
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (PersistenceConflictException conflict) when (conflict.Kind == PersistenceConflictKind.UniqueViolation)
        {
            // Hai request cùng tên vượt qua bước kiểm tra trên cùng lúc: unique index chặn request thứ hai.
            throw CategoryErrors.NameTaken(category.Name);
        }

        // Sau commit: danh sách danh mục public đổi (và DTO sản phẩm mang categoryName).
        await catalogCache.InvalidateCategoriesAsync(cancellationToken);

        return new AdminCategoryDto(category.Id, category.Name, 0, 0, category.CreatedAt, category.UpdatedAt);
    }
}
