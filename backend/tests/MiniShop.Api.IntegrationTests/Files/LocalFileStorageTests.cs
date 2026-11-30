using Microsoft.Extensions.Options;
using MiniShop.Infrastructure.Files;

namespace MiniShop.Api.IntegrationTests.Files;

public sealed class LocalFileStorageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"minishop-files-{Guid.NewGuid():N}");
    private readonly LocalFileStorage _storage;
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public LocalFileStorageTests() =>
        _storage = new LocalFileStorage(Options.Create(new FileStorageOptions { RootPath = _root }));

    [Fact]
    public async Task Save_writes_content_under_guid_name_and_delete_removes_it()
    {
        await using var content = new MemoryStream([1, 2, 3]);

        var relativePath = await _storage.SaveAsync(content, "products", ".png", _ct);

        relativePath.ShouldMatch("^products/[0-9a-f]{32}\\.png$");
        var fullPath = Path.Combine(_root, relativePath);
        (await File.ReadAllBytesAsync(fullPath, _ct)).ShouldBe([1, 2, 3]);

        await _storage.DeleteAsync(relativePath, _ct);
        File.Exists(fullPath).ShouldBeFalse();
        await _storage.DeleteAsync(relativePath, _ct); // xoá lần 2 không lỗi
    }

    [Theory]
    [InlineData("../x", ".png")]
    [InlineData("Products", ".png")]
    [InlineData("products", "png")]
    [InlineData("products", ".p/ng")]
    public async Task Save_rejects_unsafe_folder_or_extension(string folder, string extension)
    {
        await using var content = new MemoryStream([1]);

        await Should.ThrowAsync<ArgumentException>(() => _storage.SaveAsync(content, folder, extension, _ct));
    }

    [Fact]
    public async Task Save_works_when_root_path_has_trailing_separator()
    {
        var storage = new LocalFileStorage(Options.Create(
            new FileStorageOptions { RootPath = _root + Path.DirectorySeparatorChar }));
        await using var content = new MemoryStream([7]);

        var relativePath = await storage.SaveAsync(content, "products", ".jpg", _ct);

        File.Exists(Path.Combine(_root, relativePath)).ShouldBeTrue();
        await Should.ThrowAsync<ArgumentException>(() => storage.DeleteAsync("../outside.txt", _ct));
    }

    [Fact]
    public async Task Delete_rejects_path_outside_root() =>
        await Should.ThrowAsync<ArgumentException>(() => _storage.DeleteAsync("../outside.txt", _ct));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
