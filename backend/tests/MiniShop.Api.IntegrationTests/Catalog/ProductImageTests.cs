using MiniShop.Application.Features.Catalog;

namespace MiniShop.Api.IntegrationTests.Catalog;

/// <summary>Nhận diện ảnh bằng magic bytes và đổi qua lại đường dẫn kho ↔ URL tĩnh (thuần, không I/O).</summary>
public sealed class ProductImageTests
{
    public static TheoryData<byte[], string?> Signatures => new()
    {
        { [0xFF, 0xD8, 0xFF, 0xE0], ".jpg" },
        { [0xFF, 0xD8, 0xFF, 0xDB, 0x00], ".jpg" },
        { [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00], ".png" },
        { [.. "RIFF"u8, 0x10, 0x00, 0x00, 0x00, .. "WEBP"u8], ".webp" },
        { [.. "RIFF"u8, 0x10, 0x00, 0x00, 0x00, .. "WAVE"u8], null },        // RIFF nhưng là âm thanh
        { [.. "RIFF"u8, 0x10, 0x00, 0x00, 0x00, .. "WEB"u8], null },         // thiếu 1 byte
        { [0x4D, 0x5A, 0x90, 0x00], null },                                  // EXE
        { [.. "GIF89a"u8], null },
        { [.. "<svg"u8], null },
        { [0x89, 0x50, 0x4E, 0x47], null },                                  // PNG cụt
        { [0xFF, 0xD8], null },
        { [], null },
    };

    [Theory]
    [MemberData(nameof(Signatures))]
    public void DetectExtension_trusts_only_the_file_signature(byte[] header, string? expected) =>
        ProductImage.DetectExtension(header).ShouldBe(expected);

    [Fact]
    public void Storage_path_and_public_url_round_trip()
    {
        var url = ProductImage.ToPublicUrl("products/abc.webp");

        url.ShouldBe("/uploads/products/abc.webp");
        ProductImage.ToStoragePath(url).ShouldBe("products/abc.webp");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("https://cdn.example.com/a.jpg")]
    [InlineData("/uploadsx/a.jpg")]
    public void Url_outside_the_file_store_has_no_storage_path(string? url) =>
        ProductImage.ToStoragePath(url).ShouldBeNull();
}
