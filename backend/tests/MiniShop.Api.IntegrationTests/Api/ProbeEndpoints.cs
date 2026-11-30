using FluentValidation;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Behaviors;
using MiniShop.Application.Common;
using MiniShop.Domain.Common;
using MiniShop.Domain.Ordering;

namespace MiniShop.Api.IntegrationTests.Api;

/// <summary>
/// Endpoint CHỈ có trong test. Gắn vào CUỐI pipeline thật (sau <c>next(app)</c>), nên exception ném ra ở đây đi
/// ngược qua đúng các middleware của Program.cs (ExceptionHandler → CorrelationId → ...). Nhờ vậy không phải
/// thêm endpoint mẫu vào code production trước khi có use case thật (T2.2+).
/// </summary>
internal sealed class ProbeEndpoints : IStartupFilter
{
    public const string Validation = "/__probe/validation";
    public const string ValidationOk = "/__probe/validation-ok";
    public const string NotFound = "/__probe/not-found";
    public const string NotOwned = "/__probe/not-owned";
    public const string InvalidTransition = "/__probe/invalid-transition";
    public const string Domain = "/__probe/domain";
    public const string Concurrency = "/__probe/concurrency";
    public const string Unhandled = "/__probe/unhandled";
    public const string WhoAmI = "/__probe/whoami";
    public const string Client = "/__probe/client";
    public const string SecretMessage = "secret-connection-string-Password=hunter2";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        next(app);
        app.Run(HandleAsync);
    };

    private static async Task HandleAsync(HttpContext context)
    {
        switch (context.Request.Path.Value)
        {
            case Validation:
                await SendThroughValidationAsync(new ProbeCommand("", 0, new ProbeAddress("")), context);
                break;
            case ValidationOk:
                await SendThroughValidationAsync(new ProbeCommand("An", 1, new ProbeAddress("700000")), context);
                break;
            case NotFound:
                throw new NotFoundException("Product", Guid.Empty);
            case NotOwned:
                throw new OrderNotOwnedException(Guid.Empty);
            case InvalidTransition:
                throw new InvalidOrderStateTransitionException(OrderStatus.Confirmed, "cancel");
            case Domain:
                throw new DomainException("order.product_unavailable", "Product is not available.");
            case Concurrency:
                throw new DbUpdateConcurrencyException("Row version mismatch.");
            case Unhandled:
                throw new InvalidOperationException(SecretMessage);
            case WhoAmI:
                // Principal do UseAuthentication (JwtBearer) dựng; ICurrentUser là adapter thật của Api.
                var currentUser = context.RequestServices.GetRequiredService<ICurrentUser>();
                await context.Response.WriteAsJsonAsync(
                    new WhoAmIResponse(currentUser.UserId, context.User.IsInRole("Customer"), context.User.IsInRole("Admin")),
                    context.RequestAborted);
                break;
            case Client:
                // IP/scheme mà phần còn lại của pipeline (rate limiter, log) nhìn thấy — sau UseForwardedHeaders.
                await context.Response.WriteAsJsonAsync(
                    new ClientResponse(context.Connection.RemoteIpAddress?.ToString(), context.Request.Scheme),
                    context.RequestAborted);
                break;
            default:
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                break;
        }
    }

    /// <summary>Chạy <see cref="ValidationBehavior{TMessage,TResponse}"/> thật với validator mẫu, rồi "handler" trả 200.</summary>
    private static async Task SendThroughValidationAsync(ProbeCommand command, HttpContext context)
    {
        var behavior = new ValidationBehavior<ProbeCommand, string>([new ProbeCommandValidator()]);
        var result = await behavior.Handle(command, (_, _) => ValueTask.FromResult("handled"), context.RequestAborted);
        await context.Response.WriteAsync(result, context.RequestAborted);
    }
}

internal sealed record ClientResponse(string? RemoteIp, string Scheme);

internal sealed record WhoAmIResponse(Guid? UserId, bool IsCustomer, bool IsAdmin);

internal sealed record ProbeAddress(string PostalCode);

internal sealed record ProbeCommand(string ReceiverName, int Quantity, ProbeAddress ShippingAddress) : ICommand<string>;

internal sealed class ProbeCommandValidator : AbstractValidator<ProbeCommand>
{
    public ProbeCommandValidator()
    {
        RuleFor(x => x.ReceiverName).NotEmpty().WithMessage("Vui lòng nhập tên người nhận.");
        RuleFor(x => x.Quantity).InclusiveBetween(1, 99).WithMessage("Số lượng từ 1 đến 99.");
        RuleFor(x => x.ShippingAddress.PostalCode).NotEmpty().WithMessage("Vui lòng nhập mã bưu chính.");
    }
}
