using Microsoft.Extensions.Options;
using MiniShop.Infrastructure.Identity;

namespace MiniShop.Api.Security;

/// <summary>
/// Ngoài Development, <c>Jwt:SigningKey</c> là khoá MẪU công khai (tiền tố <c>DEV-ONLY</c> hoặc chứa <c>change-me</c>,
/// vd. mặc định của compose) → log Warning lúc khởi động: ai đọc repo cũng ký được JWT Admin. Chỉ cảnh báo, không chặn,
/// để demo compose "1 lệnh" vẫn chạy; triển khai thật đặt <c>JWT_SIGNING_KEY</c> (<c>openssl rand -base64 48</c>).
/// </summary>
/// <remarks>Chạy như hosted service: sau <c>ValidateOnStart</c> (khoá thiếu/ngắn đã làm app dừng trước đó).</remarks>
internal sealed partial class SampleSigningKeyCheck(
    IHostEnvironment environment,
    IOptions<JwtOptions> jwt,
    ILogger<SampleSigningKeyCheck> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!environment.IsDevelopment() && IsSampleKey(jwt.Value.SigningKey))
        {
            LogSampleSigningKey(logger, environment.EnvironmentName); // không log giá trị khoá
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    internal static bool IsSampleKey(string? signingKey) =>
        signingKey is not null
        && (signingKey.TrimStart().StartsWith("DEV-ONLY", StringComparison.OrdinalIgnoreCase)
            || signingKey.Contains("change-me", StringComparison.OrdinalIgnoreCase));

    [LoggerMessage(Level = LogLevel.Warning, Message = "Jwt:SigningKey is a PUBLIC sample key in environment {Environment}: anyone can forge access tokens. Set Jwt__SigningKey (compose: JWT_SIGNING_KEY) to a random secret, e.g. `openssl rand -base64 48`")]
    private static partial void LogSampleSigningKey(ILogger logger, string environment);
}
