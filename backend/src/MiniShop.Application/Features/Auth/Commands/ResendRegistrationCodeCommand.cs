using FluentValidation;
using Mediator;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;

namespace MiniShop.Application.Features.Auth.Commands;

/// <summary>
/// Gửi lại mã OTP cho một đăng ký đang chờ: mã mới, hạn mới, đặt lại số lần nhập sai; mã cũ mất hiệu lực. Chỉ sau
/// <see cref="RegistrationOtpSettings.ResendCooldown"/> kể từ lần gửi trước (429 nếu sớm hơn).
/// </summary>
public sealed record ResendRegistrationCodeCommand(string Email) : ICommand<RegistrationPending>
{
    public override string ToString() => $"{nameof(ResendRegistrationCodeCommand)} {{ Email = {Email} }}";
}

public sealed class ResendRegistrationCodeCommandValidator : AbstractValidator<ResendRegistrationCodeCommand>
{
    public ResendRegistrationCodeCommandValidator() =>
        RuleFor(x => x.Email)
            .NotEmpty().WithMessage("Vui lòng nhập email.")
            .MaximumLength(RegisterCommand.EmailMaxLength).WithMessage("Email quá dài.");
}

public sealed class ResendRegistrationCodeCommandHandler(
    IPendingRegistrationStore store,
    IEmailSender emailSender,
    RegistrationOtpSettings settings,
    TimeProvider time) : ICommandHandler<ResendRegistrationCodeCommand, RegistrationPending>
{
    public async ValueTask<RegistrationPending> Handle(ResendRegistrationCodeCommand command, CancellationToken cancellationToken)
    {
        var email = RegistrationOtp.NormalizeEmail(command.Email);
        var now = time.GetUtcNow();

        var pending = await store.GetAsync(email, cancellationToken)
            ?? throw new InvalidRequestException(RegistrationErrors.ExpiredCode, RegistrationErrors.ExpiredMessage);
        RegistrationOtp.EnsureResendAllowed(pending, now);

        return await RegistrationOtp.IssueAsync(
            email, pending.FullName, pending.PasswordHash, store, emailSender, settings, now, cancellationToken);
    }
}
