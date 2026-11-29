using FluentValidation;
using Mediator;
using Microsoft.Extensions.DependencyInjection;

namespace MiniShop.Application;

/// <summary>Chạy mọi validator của message TRƯỚC handler; sai → ValidationException → Api trả 400 theo field.</summary>
public sealed class ValidationBehavior<TMessage, TResponse>(IEnumerable<IValidator<TMessage>> validators)
    : IPipelineBehavior<TMessage, TResponse>
    where TMessage : notnull, IMessage
{
    public async ValueTask<TResponse> Handle(TMessage message, MessageHandlerDelegate<TMessage, TResponse> next, CancellationToken ct)
    {
        var failures = new List<FluentValidation.Results.ValidationFailure>();
        foreach (var validator in validators)
        {
            failures.AddRange((await validator.ValidateAsync(message, ct)).Errors);
        }
        if (failures.Count > 0) throw new ValidationException(failures);
        return await next(message, ct);
    }
}

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services) =>
        services.AddValidatorsFromAssemblyContaining<GetProductsQuery>(ServiceLifetime.Scoped);
}
