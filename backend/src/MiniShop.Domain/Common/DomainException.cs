namespace MiniShop.Domain.Common;

/// <summary>Lỗi vi phạm quy tắc nghiệp vụ. <see cref="Code"/> ổn định để tầng Api map sang ProblemDetails/HTTP status.</summary>
public class DomainException : Exception
{
    public DomainException(string code, string message)
        : base(message) => Code = code;

    public DomainException(string code, string message, Exception innerException)
        : base(message, innerException) => Code = code;

    public string Code { get; }
}
