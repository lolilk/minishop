using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using MiniShop.Application.Features.Catalog;
using MiniShop.Infrastructure.Files;

namespace MiniShop.Api.Middleware;

internal static class UploadedFiles
{
    /// <summary>
    /// Phục vụ ảnh đã upload (thư mục gốc của kho file, trong container là volume) tại
    /// <see cref="ProductImage.PublicPathPrefix"/>, không cần đăng nhập (ảnh sản phẩm là dữ liệu public).
    /// </summary>
    /// <remarks>
    /// Chỉ phục vụ đúng 3 định dạng ảnh được nhận khi upload — file khác (kể cả lỡ nằm trong thư mục) trả 404.
    /// <c>nosniff</c>: trình duyệt không đoán lại kiểu nội dung. Tên file là GUID không bao giờ ghi đè (đổi ảnh = file
    /// mới) nên cache dài hạn <c>immutable</c> an toàn.
    /// </remarks>
    public static WebApplication UseUploadedFiles(this WebApplication app)
    {
        var root = app.Services.GetRequiredService<IOptions<FileStorageOptions>>().Value.GetFullRootPath();
        Directory.CreateDirectory(root); // PhysicalFileProvider cần thư mục có sẵn (volume mới còn rỗng)

        var contentTypes = new FileExtensionContentTypeProvider(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".jpg"] = "image/jpeg",
            [".png"] = "image/png",
            [".webp"] = "image/webp",
        });

        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = new PhysicalFileProvider(root),
            RequestPath = ProductImage.PublicPathPrefix,
            ContentTypeProvider = contentTypes,
            ServeUnknownFileTypes = false,
            OnPrepareResponse = context =>
            {
                var headers = context.Context.Response.Headers;
                headers.XContentTypeOptions = "nosniff";
                headers.CacheControl = "public, max-age=31536000, immutable";
            },
        });

        return app;
    }
}
