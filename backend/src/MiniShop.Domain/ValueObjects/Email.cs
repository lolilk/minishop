using MiniShop.Domain.Common;

namespace MiniShop.Domain.ValueObjects;

/// <summary>
/// Địa chỉ email đã chuẩn hoá (trim + lowercase). Chỉ kiểm tra cấu trúc cơ bản;
/// validate chi tiết cho người dùng làm ở FluentValidation tại biên.
/// </summary>
public sealed record Email
{
    public const int MaxLength = 254;

    private Email(string value) => Value = value;

    public string Value { get; }

    public static Email Create(string? raw)
    {
        var value = raw?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!IsWellFormed(value))
        {
            throw new DomainException("email.invalid", "Email is invalid.");
        }

        return new Email(value);
    }

    public override string ToString() => Value;

    private static bool IsWellFormed(string value)
    {
        if (value.Length is 0 or > MaxLength || value.Any(char.IsWhiteSpace))
        {
            return false;
        }

        var at = value.IndexOf('@', StringComparison.Ordinal);
        if (at <= 0 || at != value.LastIndexOf('@'))
        {
            return false;
        }

        var domain = value[(at + 1)..];
        return domain.Contains('.', StringComparison.Ordinal)
               && !domain.StartsWith('.')
               && !domain.EndsWith('.')
               && !domain.Contains("..", StringComparison.Ordinal);
    }
}
