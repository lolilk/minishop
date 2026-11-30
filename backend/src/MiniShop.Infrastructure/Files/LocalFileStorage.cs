using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using MiniShop.Application.Abstractions;

namespace MiniShop.Infrastructure.Files;

/// <summary>Lưu file lên đĩa cục bộ (volume) dưới <see cref="FileStorageOptions.RootPath"/>.</summary>
internal sealed partial class LocalFileStorage(IOptions<FileStorageOptions> options) : IFileStorage
{
    // Bỏ dấu phân cách cuối ("/app/uploads/" → "/app/uploads") để phép kiểm StartsWith bên dưới đúng.
    private readonly string _root = options.Value.GetFullRootPath();

    public async Task<string> SaveAsync(Stream content, string folder, string extension, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (!FolderPattern().IsMatch(folder))
        {
            throw new ArgumentException("Folder must be a single lowercase segment.", nameof(folder));
        }

        if (!ExtensionPattern().IsMatch(extension))
        {
            throw new ArgumentException("Extension must look like '.jpg'.", nameof(extension));
        }

        var relativePath = $"{folder}/{Guid.CreateVersion7():N}{extension}";
        var fullPath = ResolveInsideRoot(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        // CreateNew: tên GUID nên không bao giờ ghi đè file có sẵn.
        await using var file = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            bufferSize: 81920, useAsync: true);
        await content.CopyToAsync(file, cancellationToken);
        return relativePath;
    }

    public Task DeleteAsync(string relativePath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        File.Delete(ResolveInsideRoot(relativePath)); // không có file thì File.Delete không ném lỗi
        return Task.CompletedTask;
    }

    /// <summary>Chặn path traversal: đường dẫn cuối cùng phải nằm trong thư mục gốc.</summary>
    private string ResolveInsideRoot(string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        var fullPath = Path.GetFullPath(Path.Combine(_root, relativePath));
        if (!fullPath.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new ArgumentException("Path escapes the storage root.", nameof(relativePath));
        }

        return fullPath;
    }

    [GeneratedRegex("^[a-z0-9-]{1,50}$")]
    private static partial Regex FolderPattern();

    [GeneratedRegex(@"^\.[a-z0-9]{1,10}$")]
    private static partial Regex ExtensionPattern();
}
