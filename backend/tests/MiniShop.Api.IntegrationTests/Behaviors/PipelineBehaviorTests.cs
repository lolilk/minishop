using FluentValidation;
using Mediator;
using Microsoft.Extensions.Logging.Abstractions;
using MiniShop.Application.Behaviors;

namespace MiniShop.Api.IntegrationTests.Behaviors;

public sealed class PipelineBehaviorTests
{
    private static readonly MessageHandlerDelegate<SampleCommand, int> _handler = (_, _) => ValueTask.FromResult(42);

    [Fact]
    public async Task Validation_without_validators_calls_next()
    {
        var behavior = new ValidationBehavior<SampleCommand, int>([]);

        var result = await behavior.Handle(new SampleCommand(""), _handler, TestContext.Current.CancellationToken);

        result.ShouldBe(42);
    }

    [Fact]
    public async Task Validation_collects_failures_from_every_validator_and_skips_handler()
    {
        var handlerCalled = false;
        var behavior = new ValidationBehavior<SampleCommand, int>([new NameRequired(), new NameMinLength()]);

        var ex = await Should.ThrowAsync<ValidationException>(async () => await behavior.Handle(
            new SampleCommand(""),
            (_, _) =>
            {
                handlerCalled = true;
                return ValueTask.FromResult(0);
            },
            TestContext.Current.CancellationToken));

        ex.Errors.Select(e => e.ErrorMessage).ShouldBe(["required", "too short"], ignoreOrder: true);
        handlerCalled.ShouldBeFalse();
    }

    [Fact]
    public async Task Logging_behavior_returns_handler_result_and_rethrows_handler_exception()
    {
        var behavior = new LoggingBehavior<SampleCommand, int>(NullLogger<LoggingBehavior<SampleCommand, int>>.Instance);

        (await behavior.Handle(new SampleCommand("x"), _handler, TestContext.Current.CancellationToken)).ShouldBe(42);
        await Should.ThrowAsync<InvalidOperationException>(async () => await behavior.Handle(
            new SampleCommand("x"),
            (_, _) => throw new InvalidOperationException("boom"),
            TestContext.Current.CancellationToken));
    }

    public sealed record SampleCommand(string Name) : ICommand<int>;

    private sealed class NameRequired : AbstractValidator<SampleCommand>
    {
        public NameRequired() => RuleFor(x => x.Name).NotEmpty().WithMessage("required");
    }

    private sealed class NameMinLength : AbstractValidator<SampleCommand>
    {
        public NameMinLength() => RuleFor(x => x.Name).MinimumLength(2).WithMessage("too short");
    }
}
