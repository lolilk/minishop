using FluentValidation;
using Mediator;
using Microsoft.Extensions.Logging;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;

namespace MiniShop.Application.Features.Catalog.Commands;

/// <summary>
/// F16 — Admin tải lên (hoặc thay) ảnh duy nhất của sản phẩm. Tối đa <see cref="ProductImage.MaxBytes"/>; định dạng
/// xác định bằng magic bytes JPEG/PNG/WebP — tên và đuôi file client gửi bị bỏ qua hoàn toàn (file <c>.exe</c> đổi đuôi
/// <c>.jpg</c> → 400). Lưu qua <see cref="IFileStorage"/> với tên GUID; ảnh cũ bị xoá sau khi lưu thành công.
/// </summary>
/// <param name="ProductId">Sản phẩm (chưa xoá; ẩn vẫn được).</param>
/// <param name="File">Nội dung file; <c>null</c> khi request không có file.</param>
/// <param name="Length">Số byte của file.</param>
public sealed record UploadProductImageCommand(Guid ProductId, Stream? File, long Length) : ICommand<AdminProductDto>;

public sealed class UploadProductImageCommandValidator : AbstractValidator<UploadProductImageCommand>
{
    public UploadProductImageCommandValidator()
    {
        RuleFor(x => x.ProductId).NotEqual(Guid.Empty).WithMessage("Sản phẩm không hợp lệ.");
        RuleFor(x => x.File).NotNull().WithMessage("Vui lòng chọn ảnh.");
        When(x => x.File is not null, () => RuleFor(x => x.Length)
            .GreaterThan(0).WithMessage("File ảnh rỗng.")
            .LessThanOrEqualTo(ProductImage.MaxBytes).WithMessage($"Ảnh tối đa {ProductImage.MaxBytes / (1024 * 1024)} MB.")
            .OverridePropertyName(ProductErrors.FileField));
    }
}

public sealed partial class UploadProductImageCommandHandler(
    IProductRepository products,
    IFileStorage fileStorage,
    IAdminCatalogQueries adminCatalog,
    IUnitOfWork unitOfWork,
    ICatalogCacheInvalidator catalogCache,
    ILogger<UploadProductImageCommandHandler> logger) : ICommandHandler<UploadProductImageCommand, AdminProductDto>
{
    public async ValueTask<AdminProductDto> Handle(UploadProductImageCommand command, CancellationToken cancellationToken)
    {
        var product = await products.GetByIdAsync(command.ProductId, cancellationToken)
            ?? throw new NotFoundException("Product", command.ProductId);

        await using var content = await ReadImageAsync(command.File!, cancellationToken);
        var extension = await DetectExtensionAsync(content, cancellationToken) ?? throw ProductErrors.UnsupportedImage();

        var storagePath = await fileStorage.SaveAsync(content, ProductImage.StorageFolder, extension, cancellationToken);
        var previousPath = ProductImage.ToStoragePath(product.ImageUrl);
        product.SetImage(ProductImage.ToPublicUrl(storagePath));
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            // DB không nhận → file mới thành mồ côi; xoá luôn (không theo token đã huỷ: phải dọn kể cả khi client bỏ đi).
            await TryDeleteAsync(storagePath);
            throw;
        }

        await catalogCache.InvalidateProductAsync(product.Id, cancellationToken);
        if (previousPath is not null)
        {
            // Sau commit: lỗi xoá file cũ chỉ để lại file thừa, không làm hỏng request.
            await TryDeleteAsync(previousPath);
        }

        return await adminCatalog.GetProductAsync(product.Id, cancellationToken)
            ?? throw new NotFoundException("Product", product.Id);
    }

    /// <summary>
    /// Đọc toàn bộ (≤ 2 MB, validator đã chặn theo độ dài khai báo) vào bộ nhớ, dừng ngay khi vượt giới hạn: không dựa
    /// vào việc stream nguồn có seek được hay độ dài khai báo có đúng không.
    /// </summary>
    private static async Task<MemoryStream> ReadImageAsync(Stream source, CancellationToken cancellationToken)
    {
        var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await source.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > ProductImage.MaxBytes)
            {
                await buffer.DisposeAsync();
                throw ProductErrors.ImageTooLarge();
            }

            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
        }

        buffer.Position = 0;
        return buffer;
    }

    private static async Task<string?> DetectExtensionAsync(MemoryStream content, CancellationToken cancellationToken)
    {
        var header = new byte[ProductImage.SignatureLength];
        var read = await content.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken);
        content.Position = 0;
        return ProductImage.DetectExtension(header.AsSpan(0, read));
    }

    private async Task TryDeleteAsync(string storagePath)
    {
        try
        {
            await fileStorage.DeleteAsync(storagePath, CancellationToken.None);
        }
#pragma warning disable CA1031 // Dọn file là best-effort: mọi lỗi I/O chỉ được log.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogDeleteFailed(logger, ex, storagePath);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not delete product image file {StoragePath}")]
    private static partial void LogDeleteFailed(ILogger logger, Exception exception, string storagePath);
}
