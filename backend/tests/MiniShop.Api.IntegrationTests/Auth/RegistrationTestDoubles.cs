using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using MiniShop.Api.IntegrationTests.Api;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;

namespace MiniShop.Api.IntegrationTests.Auth;

/// <summary>
/// Hộp thư giả: giữ mọi email "đã gửi" trong bộ nhớ để test đọc mã OTP. <see cref="FailNext"/> giả lập SMTP lỗi
/// (ném đúng exception mà <c>SmtpEmailSender</c> ném).
/// </summary>
public sealed partial class CapturingEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<EmailMessage> _sent = new();
    private int _failNext;

    public IReadOnlyList<EmailMessage> Sent => [.. _sent];

    /// <summary>Lần gửi kế tiếp sẽ lỗi 503 (một lần).</summary>
    public void FailNext() => Interlocked.Exchange(ref _failNext, 1);

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _failNext, 0) == 1)
        {
            throw new ServiceUnavailableException("email.unavailable", "Không gửi được email xác thực lúc này, vui lòng thử lại sau.", new IOException("fake"));
        }

        _sent.Enqueue(message);
        return Task.CompletedTask;
    }

    public IReadOnlyList<EmailMessage> SentTo(string email) =>
        [.. _sent.Where(m => string.Equals(m.To, email.Trim(), StringComparison.OrdinalIgnoreCase))];

    /// <summary>Mã 6 số trong email gần nhất gửi tới <paramref name="email"/>.</summary>
    public string LatestCodeFor(string email)
    {
        var sent = SentTo(email);
        var message = sent.Count > 0
            ? sent[^1]
            : throw new InvalidOperationException($"Chưa có email nào gửi tới {email}.");
        return CodePattern().Match(message.TextBody).Value;
    }

    [GeneratedRegex(@"(?<!\d)\d{6}(?!\d)")]
    private static partial Regex CodePattern();
}

/// <summary>
/// Kho đăng ký chờ trong bộ nhớ cho host test không có Redis (cùng hợp đồng với <c>RedisPendingRegistrationStore</c>,
/// kể cả hết hạn theo <see cref="PendingRegistration.ExpiresAt"/>). Bản Redis thật được kiểm riêng ở
/// <see cref="RedisPendingRegistrationStoreTests"/>.
/// </summary>
public sealed class InMemoryPendingRegistrationStore(TimeProvider time) : IPendingRegistrationStore
{
    private readonly ConcurrentDictionary<string, PendingRegistration> _items = new(StringComparer.Ordinal);

    public Task SaveAsync(PendingRegistration registration, CancellationToken cancellationToken)
    {
        _items[registration.Email] = registration with { FailedAttempts = 0 };
        return Task.CompletedTask;
    }

    public Task<PendingRegistration?> GetAsync(string email, CancellationToken cancellationToken) =>
        Task.FromResult(Live(email));

    public Task<int?> IncrementFailedAttemptsAsync(string email, CancellationToken cancellationToken)
    {
        while (Live(email) is { } current)
        {
            var next = current with { FailedAttempts = current.FailedAttempts + 1 };
            if (_items.TryUpdate(email, next, current))
            {
                return Task.FromResult<int?>(next.FailedAttempts);
            }
        }

        return Task.FromResult<int?>(null);
    }

    public Task<bool> TryConsumeAsync(string email, string codeHash, CancellationToken cancellationToken)
    {
        var current = Live(email);
        return Task.FromResult(current is not null && current.CodeHash == codeHash
            && _items.TryRemove(new KeyValuePair<string, PendingRegistration>(email, current)));
    }

    public Task RemoveAsync(string email, CancellationToken cancellationToken)
    {
        _items.TryRemove(email, out _);
        return Task.CompletedTask;
    }

    /// <summary>Đặt lại thời điểm được gửi lại (test không phải chờ cooldown thật).</summary>
    public void AllowResendNow(string email)
    {
        if (Live(email) is { } current)
        {
            _items[email] = current with { ResendAvailableAt = time.GetUtcNow() };
        }
    }

    /// <summary>Cho đăng ký chờ hết hạn ngay (giống TTL của Redis chạy tới).</summary>
    public void Expire(string email) => _items.TryRemove(email.Trim().ToLowerInvariant(), out _);

    public bool Contains(string email) => Live(email.Trim().ToLowerInvariant()) is not null;

    private PendingRegistration? Live(string email)
    {
        if (!_items.TryGetValue(email, out var item))
        {
            return null;
        }

        if (item.ExpiresAt <= time.GetUtcNow())
        {
            _items.TryRemove(new KeyValuePair<string, PendingRegistration>(email, item));
            return null;
        }

        return item;
    }
}

/// <summary>
/// Đăng ký như người dùng thật: <c>/register</c> tạo ngay (201, mặc định); khi host bật xác thực email (202) thì đọc mã
/// trong hộp thư giả → <c>/register/verify</c>.
/// </summary>
public static class RegistrationFlow
{
    public const string Register = "/api/v1/auth/register";
    public const string Verify = "/api/v1/auth/register/verify";
    public const string Resend = "/api/v1/auth/register/resend";

    /// <summary>
    /// Trả 201 + người dùng khi thành công (từ <c>/register</c> hoặc từ bước verify); nếu register lỗi (400/429…) thì trả
    /// luôn response đó.
    /// </summary>
    public static async Task<HttpResponseMessage> RegisterVerifiedAsync(
        this ApiFactory factory, HttpClient client, object body, CancellationToken cancellationToken)
    {
        var registered = await client.PostAsJsonAsync(Register, body, cancellationToken);
        if (registered.StatusCode != HttpStatusCode.Accepted)
        {
            return registered;
        }

        registered.Dispose();
        var email = JsonSerializer.SerializeToElement(body).GetProperty("email").GetString()!;
        var code = factory.Emails.LatestCodeFor(email);
        return await client.PostAsJsonAsync(Verify, new { email, otp = code }, cancellationToken);
    }
}
