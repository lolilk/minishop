using MiniShop.Domain.Catalog;
using MiniShop.Domain.ValueObjects;

namespace MiniShop.Infrastructure.Persistence.Seed;

/// <summary>Dữ liệu mẫu: 5 danh mục × 4 sản phẩm = 20 sản phẩm, trong đó 2 sản phẩm ẩn (demo Quy tắc 3).</summary>
internal static class CatalogSeedData
{
    private static readonly (string Category, (string Name, string Description, decimal Price, bool Visible)[] Products)[] _data =
    [
        ("Áo",
        [
            ("Áo thun cotton basic", "Áo thun 100% cotton, form regular.", 149_000m, true),
            ("Áo sơ mi trắng công sở", "Sơ mi vải lụa, ít nhăn.", 329_000m, true),
            ("Áo hoodie nỉ", "Hoodie nỉ bông, có mũ.", 459_000m, true),
            ("Áo polo phối viền", "Polo cá sấu, cổ phối viền.", 259_000m, false),
        ]),
        ("Quần",
        [
            ("Quần jean slim fit", "Jean co giãn nhẹ, màu xanh đậm.", 499_000m, true),
            ("Quần kaki ống đứng", "Kaki cotton, màu be.", 389_000m, true),
            ("Quần short thể thao", "Vải thun lạnh, nhanh khô.", 179_000m, true),
            ("Quần jogger nỉ", "Jogger nỉ, bo gấu.", 299_000m, true),
        ]),
        ("Giày dép",
        [
            ("Giày sneaker trắng", "Sneaker da tổng hợp, đế cao su.", 690_000m, true),
            ("Dép quai ngang", "Dép EVA siêu nhẹ.", 99_000m, true),
            ("Giày chạy bộ", "Đế êm, thoáng khí.", 1_150_000m, true),
            ("Sandal da", "Sandal da bò, quai dán.", 420_000m, true),
        ]),
        ("Phụ kiện",
        [
            ("Mũ lưỡi trai", "Mũ kaki, khoá điều chỉnh.", 129_000m, true),
            ("Thắt lưng da", "Da bò thật, khoá kim loại.", 350_000m, true),
            ("Tất cổ ngắn (5 đôi)", "Cotton, kháng khuẩn.", 89_000m, true),
            ("Kính mát thời trang", "Chống tia UV400.", 210_000m, false),
        ]),
        ("Túi xách",
        [
            ("Balo laptop 15 inch", "Chống nước, nhiều ngăn.", 590_000m, true),
            ("Túi tote canvas", "Canvas dày, in hoạ tiết.", 159_000m, true),
            ("Túi đeo chéo mini", "Vải dù, khoá kéo YKK.", 239_000m, true),
            ("Vali kéo 20 inch", "Nhựa ABS, bánh xe 360°.", 1_390_000m, true),
        ]),
    ];

    public static (IReadOnlyList<Category> Categories, IReadOnlyList<Product> Products) Build()
    {
        var categories = new List<Category>();
        var products = new List<Product>();
        foreach (var (categoryName, items) in _data)
        {
            var category = Category.Create(categoryName);
            categories.Add(category);
            products.AddRange(items.Select(p =>
                Product.Create(p.Name, p.Description, Money.Vnd(p.Price), category.Id, isVisible: p.Visible)));
        }

        return (categories, products);
    }
}
