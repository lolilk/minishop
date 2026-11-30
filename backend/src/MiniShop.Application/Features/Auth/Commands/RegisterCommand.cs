using FluentValidation;
using FluentValidation.Results;
using Mediator;
using MiniShop.Application.Abstractions;

namespace MiniShop.Application.Features.Auth.Commands;

/// <summary>
/// F5 — Đăng ký tài khoản khách. Mặc định (<see cref="RegistrationOtpSettings.RequireEmailVerification"/> = false) tạo
/// tài khoản Customer ngay. Khi bật xác thực email: kiểm dữ liệu, gửi mã OTP và giữ đăng ký ở trạng thái CHỜ (Redis, có
/// hạn); chỉ <see cref="VerifyRegistrationCommand"/> với đúng mã mới tạo tài khoản.
/// </summary>
public sealed record RegisterCommand(string FullName, string Email, string Password) : ICommand<RegisterOutcome>
{
    public const int FullNameMaxLength = 100;
    public const int EmailMaxLength = 254;

    public override string ToString() => $"{nameof(RegisterCommand)} {{ Email = {Email} }}"; // không in mật khẩu
}

public sealed class RegisterCommandValidator : AbstractValidator<RegisterCommand>
{
    public RegisterCommandValidator(IIdentityService identity)
    {
        RuleFor(x => x.FullName)
            .Must(name => !string.IsNullOrWhiteSpace(name)).WithMessage("Vui lòng nhập họ tên.")
            .MaximumLength(RegisterCommand.FullNameMaxLength).WithMessage($"Họ tên tối đa {RegisterCommand.FullNameMaxLength} ký tự.");

        // Cascade Stop: chỉ hỏi DB khi email đã đúng định dạng.
        RuleFor(x => x.Email)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Vui lòng nhập email.")
            .MaximumLength(RegisterCommand.EmailMaxLength).WithMessage("Email quá dài.")
            .EmailAddress().WithMessage("Email không hợp lệ.")
            .MustAsync(async (email, ct) => !await identity.IsEmailTakenAsync(email.Trim(), ct))
            .WithMessage(RegisterCommandHandler.EmailTakenMessage);

        // Policy mật khẩu lấy từ cấu hình Identity (một nguồn duy nhất), không lặp lại quy tắc ở đây.
        RuleFor(x => x.Password)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Vui lòng nhập mật khẩu.")
            .CustomAsync(async (password, context, ct) =>
            {
                foreach (var message in await identity.ValidatePasswordAsync(password, ct))
                {
                    context.AddFailure(nameof(RegisterCommand.Password), message);
                }
            });
    }
}

/// <summary>Đúng một trong hai: <see cref="User"/> (đã tạo tài khoản) hoặc <see cref="Pending"/> (chờ nhập mã OTP).</summary>
public sealed record RegisterOutcome(AuthenticatedUser? User, RegistrationPending? Pending);

/// <summary>
/// Khi bật xác thực email: đăng ký lại cùng email khi đang có đăng ký chờ = thay dữ liệu + mã mới (vd. gõ nhầm họ tên), nhưng vẫn tôn trọng
/// thời gian chờ gửi lại để không dùng endpoint này spam hộp thư người khác.
/// </summary>
public sealed class RegisterCommandHandler(
    IIdentityService identity,
    IPendingRegistrationStore store,
    IEmailSender emailSender,
    RegistrationOtpSettings settings,
    TimeProvider time) : ICommandHandler<RegisterCommand, RegisterOutcome>
{
    public const string EmailTakenMessage = "Email đã được sử dụng.";

    public async ValueTask<RegisterOutcome> Handle(RegisterCommand command, CancellationToken cancellationToken)
    {
        var email = RegistrationOtp.NormalizeEmail(command.Email);
        var fullName = command.FullName.Trim();
        var passwordHash = identity.HashPassword(command.Password);

        if (!settings.RequireEmailVerification)
        {
            var result = await identity.RegisterCustomerAsync(new NewCustomer(fullName, email, passwordHash, EmailConfirmed: false), cancellationToken);
            // Email vừa được tạo bằng đường khác (vd. đăng nhập Google) sau lúc validator kiểm: báo đúng ô email.
            var user = result.User
                ?? throw new ValidationException(result.Errors.Select(e => new ValidationFailure(e.Field, e.Message)));
            return new RegisterOutcome(user, null);
        }

        var now = time.GetUtcNow();
        RegistrationOtp.EnsureResendAllowed(await store.GetAsync(email, cancellationToken), now);

        var pending = await RegistrationOtp.IssueAsync(
            email, fullName, passwordHash, store, emailSender, settings, now, cancellationToken);
        return new RegisterOutcome(null, pending);
    }
}
