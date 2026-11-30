using FluentValidation;
using FluentValidation.Results;
using Mediator;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;

namespace MiniShop.Application.Features.Auth.Commands;

/// <summary>F5 — Đăng ký, bước 2: nhập mã OTP đã gửi tới email. Đúng mã thì tạo tài khoản Customer (email đã xác thực).</summary>
public sealed record VerifyRegistrationCommand(string Email, string Otp) : ICommand<AuthenticatedUser>
{
    public override string ToString() => $"{nameof(VerifyRegistrationCommand)} {{ Email = {Email} }}"; // không in mã
}

public sealed class VerifyRegistrationCommandValidator : AbstractValidator<VerifyRegistrationCommand>
{
    public const string CodeFormatMessage = "Mã xác thực gồm 6 chữ số.";

    public VerifyRegistrationCommandValidator()
    {
        RuleFor(x => x.Email)
            .NotEmpty().WithMessage("Vui lòng nhập email.")
            .MaximumLength(RegisterCommand.EmailMaxLength).WithMessage("Email quá dài.");

        RuleFor(x => x.Otp)
            .Must(code => RegistrationCode.IsWellFormed(code?.Trim())).WithMessage(CodeFormatMessage);
    }
}

/// <summary>
/// <list type="bullet">
/// <item>Không còn đăng ký chờ (hết hạn/đã dùng) → 400 <see cref="RegistrationErrors.ExpiredCode"/>.</item>
/// <item>Sai mã → 400 lỗi ở ô <c>otp</c> kèm số lần còn lại; tới <see cref="RegistrationOtpSettings.MaxFailedAttempts"/>
/// thì huỷ đăng ký chờ → 400 <see cref="RegistrationErrors.AttemptsExceededCode"/>.</item>
/// <item>Đúng mã → "giành" đăng ký chờ (xoá có điều kiện, nguyên tử) rồi mới tạo tài khoản: hai request đúng mã song song
/// chỉ một cái tạo, cái kia nhận <see cref="RegistrationErrors.ExpiredCode"/>.</item>
/// </list>
/// </summary>
public sealed class VerifyRegistrationCommandHandler(
    IIdentityService identity,
    IPendingRegistrationStore store,
    RegistrationOtpSettings settings) : ICommandHandler<VerifyRegistrationCommand, AuthenticatedUser>
{
    public async ValueTask<AuthenticatedUser> Handle(VerifyRegistrationCommand command, CancellationToken cancellationToken)
    {
        var email = RegistrationOtp.NormalizeEmail(command.Email);
        var code = command.Otp.Trim();

        var pending = await store.GetAsync(email, cancellationToken)
            ?? throw new InvalidRequestException(RegistrationErrors.ExpiredCode, RegistrationErrors.ExpiredMessage);

        if (pending.FailedAttempts >= settings.MaxFailedAttempts)
        {
            await store.RemoveAsync(email, cancellationToken);
            throw new InvalidRequestException(RegistrationErrors.AttemptsExceededCode, RegistrationErrors.AttemptsExceededMessage);
        }

        if (!RegistrationCode.Verify(email, code, pending.CodeHash))
        {
            var failed = await store.IncrementFailedAttemptsAsync(email, cancellationToken)
                ?? throw new InvalidRequestException(RegistrationErrors.ExpiredCode, RegistrationErrors.ExpiredMessage);
            if (failed >= settings.MaxFailedAttempts)
            {
                await store.RemoveAsync(email, cancellationToken);
                throw new InvalidRequestException(RegistrationErrors.AttemptsExceededCode, RegistrationErrors.AttemptsExceededMessage);
            }

            throw new ValidationException(
                [new ValidationFailure(nameof(VerifyRegistrationCommand.Otp), RegistrationErrors.WrongCodeMessage(settings.MaxFailedAttempts - failed))]);
        }

        if (!await store.TryConsumeAsync(email, pending.CodeHash, cancellationToken))
        {
            throw new InvalidRequestException(RegistrationErrors.ExpiredCode, RegistrationErrors.ExpiredMessage);
        }

        var result = await identity.RegisterCustomerAsync(
            new NewCustomer(pending.FullName, pending.Email, pending.PasswordHash, EmailConfirmed: true), cancellationToken);

        // Email vừa được tạo bằng đường khác (vd. đăng nhập Google) trong lúc chờ mã: báo đúng ô email như validator.
        return result.User
            ?? throw new ValidationException(result.Errors.Select(e => new ValidationFailure(e.Field, e.Message)));
    }
}
