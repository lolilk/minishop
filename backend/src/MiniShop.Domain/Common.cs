using System.Text.RegularExpressions;

namespace MiniShop.Domain;

/// <summary>Trường audit: Infrastructure tự điền bằng interceptor khi SaveChanges (đề BE#7).</summary>
public abstract class AuditableEntity
{
    public DateTimeOffset CreatedAt { get; private set; }
    public string? CreatedBy { get; private set; }
    public DateTimeOffset? UpdatedAt { get; private set; }
    public string? UpdatedBy { get; private set; }
}

/// <summary>Value object Email: luôn hợp lệ, luôn viết thường (đề BE#3).</summary>
public sealed partial record Email
{
    public string Value { get; }

    private Email(string value) => Value = value;

    public static Email Create(string? raw)
    {
        var value = (raw ?? string.Empty).Trim().ToLowerInvariant();
        return Pattern().IsMatch(value) ? new Email(value) : throw new DomainException("Email không hợp lệ.");
    }

    public override string ToString() => Value;

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex Pattern();
}
