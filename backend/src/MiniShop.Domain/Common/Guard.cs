namespace MiniShop.Domain.Common;

/// <summary>Kiểm tra invariant dùng chung trong Domain; vi phạm thì ném <see cref="DomainException"/>.</summary>
internal static class Guard
{
    /// <summary>Trả về chuỗi đã trim; ném lỗi nếu rỗng hoặc dài hơn <paramref name="maxLength"/>.</summary>
    public static string RequiredText(string? value, int maxLength, string code, string field)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            throw new DomainException(code, $"{field} is required.");
        }

        if (trimmed.Length > maxLength)
        {
            throw new DomainException(code, $"{field} must be at most {maxLength} characters.");
        }

        return trimmed;
    }

    /// <summary>Trả về chuỗi đã trim hoặc <c>null</c> nếu rỗng; ném lỗi nếu dài hơn <paramref name="maxLength"/>.</summary>
    public static string? OptionalText(string? value, int maxLength, string code, string field)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return trimmed.Length > maxLength
            ? throw new DomainException(code, $"{field} must be at most {maxLength} characters.")
            : trimmed;
    }

    public static Guid RequiredId(Guid id, string code, string field) =>
        id == Guid.Empty ? throw new DomainException(code, $"{field} is required.") : id;
}
