namespace MiniShop.Infrastructure.Persistence;

/// <summary>
/// Collation ICU của PostgreSQL (image <c>postgres:17-alpine</c> build kèm ICU). So sánh/sắp xếp theo ngôn ngữ thay vì
/// theo byte UTF-8 — sắp theo byte thì "Áo", "Đồ chơi" đứng sau "Túi xách".
/// </summary>
internal static class Collations
{
    /// <summary>
    /// Không phân biệt hoa thường nhưng CÓ phân biệt dấu (ICU strength 2): "Áo" = "ÁO" = "áo", còn "Áo" ≠ "Ao".
    /// Nondeterministic nên dùng được cho unique index và phép <c>=</c>, không dùng cho LIKE/ORDER BY.
    /// Khai báo trong model (<see cref="AppDbContext"/>) để migration tạo ra.
    /// </summary>
    public const string CaseInsensitive = "case_insensitive";

    /// <summary>Locale ICU của <see cref="CaseInsensitive"/>.</summary>
    public const string CaseInsensitiveLocale = "und-u-ks-level2";

    /// <summary>Thứ tự từ điển tiếng Việt (A, Ă, Â, B, …, D, Đ, …) — collation ICU có sẵn, dùng trong ORDER BY.</summary>
    public const string Vietnamese = "vi-x-icu";
}
