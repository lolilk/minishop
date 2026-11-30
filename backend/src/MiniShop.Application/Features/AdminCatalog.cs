using FluentValidation;
using Mediator;
using MiniShop.Domain;

namespace MiniShop.Application;

// ---------- Danh mục ----------
public sealed record CreateCategoryCommand(string Name) : ICommand<CategoryDto>;
public sealed record UpdateCategoryCommand(Guid Id, string Name) : ICommand<CategoryDto>;
public sealed record DeleteCategoryCommand(Guid Id) : ICommand;

public sealed class CreateCategoryCommandValidator : AbstractValidator<CreateCategoryCommand>
{
    public CreateCategoryCommandValidator() =>
        RuleFor(x => x.Name).NotEmpty().WithMessage("Nhập tên danh mục.").MaximumLength(100).WithMessage("Tối đa 100 ký tự.");
}

public sealed class UpdateCategoryCommandValidator : AbstractValidator<UpdateCategoryCommand>
{
    public UpdateCategoryCommandValidator() =>
        RuleFor(x => x.Name).NotEmpty().WithMessage("Nhập tên danh mục.").MaximumLength(100).WithMessage("Tối đa 100 ký tự.");
}

public sealed class DeleteCategoryCommandValidator : AbstractValidator<DeleteCategoryCommand>
{
    public DeleteCategoryCommandValidator() => RuleFor(x => x.Id).NotEmpty();
}

public sealed class CategoryCommandHandlers(ICategoryRepository categories, IUnitOfWork uow, ICatalogCache cache)
    : ICommandHandler<CreateCategoryCommand, CategoryDto>, ICommandHandler<UpdateCategoryCommand, CategoryDto>,
      ICommandHandler<DeleteCategoryCommand>
{
    public async ValueTask<CategoryDto> Handle(CreateCategoryCommand c, CancellationToken ct)
    {
        if (await categories.NameExistsAsync(c.Name.Trim(), null, ct)) throw Guard.FieldError("name", "Tên danh mục đã tồn tại.");
        var category = Category.Create(c.Name);
        categories.Add(category);
        await SaveAsync(ct);
        return new CategoryDto(category.Id, category.Name);
    }

    public async ValueTask<CategoryDto> Handle(UpdateCategoryCommand c, CancellationToken ct)
    {
        var category = await categories.GetAsync(c.Id, ct) ?? throw new NotFoundException("Không tìm thấy danh mục.");
        if (await categories.NameExistsAsync(c.Name.Trim(), c.Id, ct)) throw Guard.FieldError("name", "Tên danh mục đã tồn tại.");
        category.Rename(c.Name);
        await SaveAsync(ct);
        return new CategoryDto(category.Id, category.Name);
    }

    public async ValueTask<Unit> Handle(DeleteCategoryCommand c, CancellationToken ct)
    {
        var category = await categories.GetAsync(c.Id, ct) ?? throw new NotFoundException("Không tìm thấy danh mục.");
        if (await categories.HasProductsAsync(c.Id, ct)) throw new DomainException("Danh mục còn sản phẩm, không xoá được.");
        categories.Remove(category);
        await SaveAsync(ct);
        return Unit.Value;
    }

    private async Task SaveAsync(CancellationToken ct)
    {
        await uow.SaveChangesAsync(ct);
        await cache.InvalidateAsync(ct); // khách thấy dữ liệu mới ngay
    }
}

// ---------- Sản phẩm ----------
public sealed record GetAdminProductsQuery(string? Search, int Page, int PageSize) : IQuery<PagedResult<AdminProductDto>>;

public sealed class GetAdminProductsQueryHandler(ICatalogReader reader) : IQueryHandler<GetAdminProductsQuery, PagedResult<AdminProductDto>>
{
    public async ValueTask<PagedResult<AdminProductDto>> Handle(GetAdminProductsQuery q, CancellationToken ct) =>
        await reader.ListForAdminAsync(q.Search?.Trim(), Math.Max(q.Page, 1), Math.Clamp(q.PageSize, 1, 50), ct);
}

public sealed record SaveProductCommand(Guid? Id, string Name, string Description, decimal Price, Guid CategoryId) : ICommand<CreatedDto>;
public sealed record DeleteProductCommand(Guid Id) : ICommand;
public sealed record SetProductVisibilityCommand(Guid Id, bool Hidden) : ICommand;
public sealed record UploadProductImageCommand(Guid Id, string FileName, string ContentType, long Length, Stream Content) : ICommand<string>;

public sealed class SaveProductCommandValidator : AbstractValidator<SaveProductCommand>
{
    public SaveProductCommandValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Nhập tên sản phẩm.").MaximumLength(200).WithMessage("Tối đa 200 ký tự.");
        RuleFor(x => x.Description).MaximumLength(2000).WithMessage("Mô tả tối đa 2000 ký tự.");
        RuleFor(x => x.Price).InclusiveBetween(0, 1_000_000_000).WithMessage("Giá từ 0 đến 1 tỷ.");
        RuleFor(x => x.CategoryId).NotEmpty().WithMessage("Chọn danh mục.");
    }
}

public sealed class DeleteProductCommandValidator : AbstractValidator<DeleteProductCommand>
{
    public DeleteProductCommandValidator() => RuleFor(x => x.Id).NotEmpty();
}

public sealed class SetProductVisibilityCommandValidator : AbstractValidator<SetProductVisibilityCommand>
{
    public SetProductVisibilityCommandValidator() => RuleFor(x => x.Id).NotEmpty();
}

/// <summary>Đề BE#13: kiểm tra loại và dung lượng file upload.</summary>
public sealed class UploadProductImageCommandValidator : AbstractValidator<UploadProductImageCommand>
{
    public static readonly Dictionary<string, string> Allowed = new()
    {
        ["image/jpeg"] = ".jpg",
        ["image/png"] = ".png",
        ["image/webp"] = ".webp",
    };

    public UploadProductImageCommandValidator()
    {
        RuleFor(x => x.ContentType).Must(Allowed.ContainsKey).OverridePropertyName("file").WithMessage("Chỉ nhận ảnh JPG, PNG, WEBP.");
        RuleFor(x => x.Length).InclusiveBetween(1, 2 * 1024 * 1024).OverridePropertyName("file").WithMessage("Ảnh tối đa 2 MB.");
    }
}

public sealed class ProductCommandHandlers(
    IProductRepository products, ICategoryRepository categories, IImageStorage images, IUnitOfWork uow, ICatalogCache cache)
    : ICommandHandler<SaveProductCommand, CreatedDto>, ICommandHandler<DeleteProductCommand>,
      ICommandHandler<SetProductVisibilityCommand>, ICommandHandler<UploadProductImageCommand, string>
{
    public async ValueTask<CreatedDto> Handle(SaveProductCommand c, CancellationToken ct)
    {
        if (await categories.GetAsync(c.CategoryId, ct) is null) throw Guard.FieldError("categoryId", "Danh mục không tồn tại.");
        Product product;
        if (c.Id is { } id)
        {
            product = await products.GetAsync(id, ct) ?? throw new NotFoundException("Không tìm thấy sản phẩm.");
            product.Update(c.Name, c.Description, Money.Vnd(c.Price), c.CategoryId);
        }
        else
        {
            product = Product.Create(c.Name, c.Description, Money.Vnd(c.Price), c.CategoryId);
            products.Add(product);
        }
        await SaveAsync(ct);
        return new CreatedDto(product.Id);
    }

    public async ValueTask<Unit> Handle(DeleteProductCommand c, CancellationToken ct)
    {
        (await FindAsync(c.Id, ct)).Delete();
        await SaveAsync(ct);
        return Unit.Value;
    }

    public async ValueTask<Unit> Handle(SetProductVisibilityCommand c, CancellationToken ct)
    {
        var product = await FindAsync(c.Id, ct);
        if (c.Hidden)
        {
            product.Hide();
        }
        else
        {
            product.Show();
        }
        await SaveAsync(ct);
        return Unit.Value;
    }

    public async ValueTask<string> Handle(UploadProductImageCommand c, CancellationToken ct)
    {
        var product = await FindAsync(c.Id, ct);
        var url = await images.SaveAsync(c.Content, UploadProductImageCommandValidator.Allowed[c.ContentType], ct);
        product.SetImage(url);
        await SaveAsync(ct);
        return url;
    }

    private async Task<Product> FindAsync(Guid id, CancellationToken ct) =>
        await products.GetAsync(id, ct) ?? throw new NotFoundException("Không tìm thấy sản phẩm.");

    private async Task SaveAsync(CancellationToken ct)
    {
        await uow.SaveChangesAsync(ct);
        await cache.InvalidateAsync(ct);
    }
}
