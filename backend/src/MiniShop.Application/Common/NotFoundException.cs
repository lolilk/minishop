namespace MiniShop.Application.Common;

/// <summary>
/// Tài nguyên không tồn tại (hoặc không được phép thấy). Tầng Api map thành 404 ProblemDetails.
/// </summary>
public sealed class NotFoundException(string resource, object key)
    : Exception($"{resource} '{key}' was not found.")
{
    public string Resource { get; } = resource;

    public object Key { get; } = key;
}
