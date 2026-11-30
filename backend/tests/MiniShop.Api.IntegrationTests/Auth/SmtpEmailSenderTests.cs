using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;
using MiniShop.Infrastructure.Email;

namespace MiniShop.Api.IntegrationTests.Auth;

/// <summary>SMTP không tới được → <see cref="ServiceUnavailableException"/> (503 <c>email.unavailable</c>), không lộ exception của System.Net.Mail.</summary>
public sealed class SmtpEmailSenderTests
{
    [Fact]
    public async Task Unreachable_smtp_server_maps_to_service_unavailable()
    {
        // Cổng 1 trên loopback: không có gì lắng nghe → kết nối bị từ chối ngay.
        var sender = new SmtpEmailSender(
            Options.Create(new SmtpOptions { Host = "127.0.0.1", Port = 1, TimeoutSeconds = 5 }),
            NullLogger<SmtpEmailSender>.Instance);

        var error = await Should.ThrowAsync<ServiceUnavailableException>(() => sender.SendAsync(
            new EmailMessage("khach@test.local", "Mã xác thực", "123456"), TestContext.Current.CancellationToken));

        error.Code.ShouldBe(SmtpEmailSender.UnavailableCode);
        error.Message.ShouldBe(SmtpEmailSender.UnavailableMessage);
    }
}
