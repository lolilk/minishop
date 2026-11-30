using FluentValidation;
using FluentValidation.Results;
using Mediator;

namespace MiniShop.Application.Behaviors;

/// <summary>
/// Chạy mọi <see cref="IValidator{T}"/> của message trước handler. Có lỗi thì ném
/// <see cref="ValidationException"/>; tầng Api map thành 400 ValidationProblemDetails (<c>errors</c> theo field).
/// </summary>
/// <remarks>
/// Validator chạy tuần tự, không <c>Task.WhenAll</c>: validator async có thể dùng chung DbContext (scoped),
/// mà DbContext không cho chạy song song nhiều truy vấn.
/// </remarks>
public sealed class ValidationBehavior<TMessage, TResponse>(IEnumerable<IValidator<TMessage>> validators)
    : IPipelineBehavior<TMessage, TResponse>
    where TMessage : notnull, IMessage
{
    public async ValueTask<TResponse> Handle(
        TMessage message,
        MessageHandlerDelegate<TMessage, TResponse> next,
        CancellationToken cancellationToken)
    {
        List<ValidationFailure>? failures = null;
        foreach (var validator in validators)
        {
            var result = await validator.ValidateAsync(message, cancellationToken);
            if (!result.IsValid)
            {
                (failures ??= []).AddRange(result.Errors);
            }
        }

        if (failures is not null)
        {
            throw new ValidationException(failures);
        }

        return await next(message, cancellationToken);
    }
}
