using FluentValidation;
using FluentValidation.Results;

namespace MiniShop.Application;

public static class Guard
{
    /// <summary>Lỗi gắn với một ô nhập (vd. email trùng) → 400 + errors.{field} giống lỗi validator.</summary>
    public static ValidationException FieldError(string field, string message) => new([new ValidationFailure(field, message)]);

    public static Guid RequireUserId(this ICurrentUser user) =>
        user.UserId ?? throw new UnauthorizedException("Bạn cần đăng nhập.");
}
