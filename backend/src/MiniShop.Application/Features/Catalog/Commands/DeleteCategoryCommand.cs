using FluentValidation;
using Mediator;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;

namespace MiniShop.Application.Features.Catalog.Commands;

/// <summary>
/// F15 — Admin xoá danh mục (xoá cứng). Không có → 404. Còn sản phẩm tham chiếu — KỂ CẢ sản phẩm đã xoá mềm, vì chúng
/// vẫn giữ khoá ngoại (Restrict) để đơn cũ/lịch sử còn nguyên — → 409 <c>category.has_products</c>.
/// </summary>
public sealed record DeleteCategoryCommand(Guid Id) : ICommand;

public sealed class DeleteCategoryCommandValidator : AbstractValidator<DeleteCategoryCommand>
{
    public DeleteCategoryCommandValidator() =>
        RuleFor(x => x.Id).NotEqual(Guid.Empty).WithMessage("Danh mục không hợp lệ.");
}

public sealed class DeleteCategoryCommandHandler(
    ICategoryRepository categories,
    IUnitOfWork unitOfWork,
    ICatalogCacheInvalidator catalogCache) : ICommandHandler<DeleteCategoryCommand>
{
    public async ValueTask<Unit> Handle(DeleteCategoryCommand command, CancellationToken cancellationToken)
    {
        var category = await categories.GetByIdAsync(command.Id, cancellationToken)
            ?? throw new NotFoundException("Category", command.Id);

        var usage = await categories.CountProductsAsync(category.Id, cancellationToken);
        if (usage.Total > 0)
        {
            throw CategoryErrors.StillHasProducts(usage);
        }

        categories.Remove(category);
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (PersistenceConflictException conflict) when (conflict.Kind == PersistenceConflictKind.ForeignKeyViolation)
        {
            // Sản phẩm được tạo vào danh mục giữa lúc đếm và lúc xoá: FK Restrict chặn, không để lọt 500.
            throw CategoryErrors.StillHasProducts();
        }

        await catalogCache.InvalidateCategoriesAsync(cancellationToken);
        return Unit.Value;
    }
}
