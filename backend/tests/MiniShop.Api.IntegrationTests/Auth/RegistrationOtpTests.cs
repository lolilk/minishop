using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using MiniShop.Infrastructure.Identity;

namespace MiniShop.Api.IntegrationTests.Auth;

/// <summary>
/// Đăng ký 2 bước có OTP qua email, qua HTTP thật + PostgreSQL thật. Điểm chính: trước khi nhập đúng mã KHÔNG có dòng
/// nào trong DB (không tài khoản rác); mã chỉ dùng một lần; sai quá số lần hoặc hết hạn thì phải đăng ký lại; gửi lại mã
/// có thời gian chờ. Hộp thư và kho đăng ký chờ là bản trong bộ nhớ của <see cref="Api.ApiFactory"/>. Host bật
/// <c>Registration:RequireEmailVerification</c> (mặc định tắt — xem <see cref="DirectRegistrationTests"/>).
/// </summary>
public sealed class RegistrationOtpTests(EmailVerificationAuthApiFactory factory) : IClassFixture<EmailVerificationAuthApiFactory>
{
    private const string _password = "Secret@123";

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Register_sends_code_returns_202_and_creates_no_account_until_verified()
    {
        using var client = factory.CreateClient();
        var email = NewEmail();

        using var registered = await client.PostAsJsonAsync(RegistrationFlow.Register, new { fullName = "Nguyễn Văn A", email = "  " + email.ToUpperInvariant(), password = _password }, _ct);

        registered.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var body = await registered.Content.ReadFromJsonAsync<JsonElement>(_ct);
        body.GetProperty("email").GetString().ShouldBe(email); // đã chuẩn hoá
        var now = DateTimeOffset.UtcNow;
        body.GetProperty("expiresAt").GetDateTimeOffset().ShouldBe(now.AddMinutes(10), TimeSpan.FromMinutes(1));
        body.GetProperty("resendAvailableAt").GetDateTimeOffset().ShouldBe(now.AddSeconds(60), TimeSpan.FromSeconds(30));

        var mail = factory.Emails.SentTo(email).ShouldHaveSingleItem();
        mail.Subject.ShouldBe("Mã xác thực đăng ký MiniShop");
        mail.TextBody.ShouldContain("Nguyễn Văn A");
        factory.Emails.LatestCodeFor(email).Length.ShouldBe(6);

        (await FindUserAsync(email)).ShouldBeNull();
        factory.PendingRegistrations.Contains(email).ShouldBeTrue();

        // Chưa xác thực thì không đăng nhập được.
        using var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = _password }, _ct);
        login.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Pending_registration_keeps_only_hashes_never_the_raw_password_or_code()
    {
        using var client = factory.CreateClient();
        var email = NewEmail();
        await RegisterAsync(client, email);
        var code = factory.Emails.LatestCodeFor(email);

        var pending = (await factory.PendingRegistrations.GetAsync(email, _ct)).ShouldNotBeNull();

        pending.PasswordHash.ShouldNotContain(_password);
        pending.CodeHash.ShouldNotContain(code);
        using var scope = factory.Services.CreateScope();
        var hasher = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>().PasswordHasher;
        hasher.VerifyHashedPassword(new AppUser(), pending.PasswordHash, _password).ShouldNotBe(PasswordVerificationResult.Failed);
    }

    [Fact]
    public async Task Correct_code_creates_confirmed_customer_once_and_the_code_cannot_be_reused()
    {
        using var client = factory.CreateClient();
        var email = NewEmail();
        await RegisterAsync(client, email);
        var code = factory.Emails.LatestCodeFor(email);

        using var verified = await client.PostAsJsonAsync(RegistrationFlow.Verify, new { email, otp = code }, _ct);

        verified.StatusCode.ShouldBe(HttpStatusCode.Created);
        var user = await verified.Content.ReadFromJsonAsync<JsonElement>(_ct);
        user.GetProperty("email").GetString().ShouldBe(email);
        user.GetProperty("roles").EnumerateArray().Select(r => r.GetString()).ShouldBe(["Customer"]);
        var saved = (await FindUserAsync(email)).ShouldNotBeNull();
        saved.EmailConfirmed.ShouldBeTrue();
        saved.FullName.ShouldBe("Khách OTP");
        factory.PendingRegistrations.Contains(email).ShouldBeFalse();

        using var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = _password }, _ct);
        login.StatusCode.ShouldBe(HttpStatusCode.OK);

        using var reused = await client.PostAsJsonAsync(RegistrationFlow.Verify, new { email, otp = code }, _ct);
        await ShouldBeProblemAsync(reused, HttpStatusCode.BadRequest, "auth.registration_expired");
    }

    [Fact]
    public async Task Wrong_code_reports_remaining_attempts_and_fifth_failure_cancels_the_registration()
    {
        using var client = factory.CreateClient();
        var email = NewEmail();
        await RegisterAsync(client, email);
        var code = factory.Emails.LatestCodeFor(email);
        var wrong = code == "000000" ? "111111" : "000000";

        for (var remaining = 4; remaining >= 1; remaining--)
        {
            using var response = await client.PostAsJsonAsync(RegistrationFlow.Verify, new { email, otp = wrong }, _ct);
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            var errors = (await response.Content.ReadFromJsonAsync<JsonElement>(_ct)).GetProperty("errors");
            errors.EnumerateObject().Select(p => p.Name).ShouldBe(["otp"]);
            errors.GetProperty("otp")[0].GetString().ShouldBe($"Mã xác thực không đúng. Bạn còn {remaining} lần thử.");
        }

        using var fifth = await client.PostAsJsonAsync(RegistrationFlow.Verify, new { email, otp = wrong }, _ct);
        await ShouldBeProblemAsync(fifth, HttpStatusCode.BadRequest, "auth.otp_attempts_exceeded");
        factory.PendingRegistrations.Contains(email).ShouldBeFalse();

        // Đã huỷ: kể cả mã đúng cũng không còn tác dụng, và không có tài khoản nào.
        using var late = await client.PostAsJsonAsync(RegistrationFlow.Verify, new { email, otp = code }, _ct);
        await ShouldBeProblemAsync(late, HttpStatusCode.BadRequest, "auth.registration_expired");
        (await FindUserAsync(email)).ShouldBeNull();
    }

    [Fact]
    public async Task Expired_registration_cannot_be_verified_and_leaves_no_account()
    {
        using var client = factory.CreateClient();
        var email = NewEmail();
        await RegisterAsync(client, email);
        var code = factory.Emails.LatestCodeFor(email);

        factory.PendingRegistrations.Expire(email); // = TTL của Redis chạy tới

        using var response = await client.PostAsJsonAsync(RegistrationFlow.Verify, new { email, otp = code }, _ct);
        var problem = await ShouldBeProblemAsync(response, HttpStatusCode.BadRequest, "auth.registration_expired");
        problem.GetProperty("title").GetString().ShouldBe("Mã xác thực đã hết hạn hoặc không còn hiệu lực. Vui lòng đăng ký lại.");
        (await FindUserAsync(email)).ShouldBeNull();
    }

    [Theory]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("12a456")]
    [InlineData("١٢٣٤٥٦")] // chữ số Ả Rập: không phải ASCII
    public async Task Malformed_code_is_rejected_by_validator_without_counting_an_attempt(string code)
    {
        using var client = factory.CreateClient();
        var email = NewEmail();
        await RegisterAsync(client, email);

        using var response = await client.PostAsJsonAsync(RegistrationFlow.Verify, new { email, otp = code }, _ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>(_ct)).GetProperty("errors");
        errors.GetProperty("otp")[0].GetString().ShouldBe("Mã xác thực gồm 6 chữ số.");
        (await factory.PendingRegistrations.GetAsync(email, _ct))!.FailedAttempts.ShouldBe(0);
    }

    [Fact]
    public async Task Resend_before_cooldown_returns_429_with_retry_after_and_sends_nothing()
    {
        using var client = factory.CreateClient();
        var email = NewEmail();
        await RegisterAsync(client, email);

        using var resend = await client.PostAsJsonAsync(RegistrationFlow.Resend, new { email }, _ct);

        await ShouldBeProblemAsync(resend, HttpStatusCode.TooManyRequests, "auth.otp_resend_too_soon");
        int.Parse(resend.Headers.GetValues("Retry-After").Single(), System.Globalization.CultureInfo.InvariantCulture)
            .ShouldBeInRange(1, 60);
        factory.Emails.SentTo(email).Count.ShouldBe(1);

        // Đăng ký lại cùng email cũng không lách được thời gian chờ.
        using var again = await client.PostAsJsonAsync(RegistrationFlow.Register, new { fullName = "Khác", email, password = _password }, _ct);
        await ShouldBeProblemAsync(again, HttpStatusCode.TooManyRequests, "auth.otp_resend_too_soon");
    }

    [Fact]
    public async Task Resend_after_cooldown_sends_new_code_and_invalidates_the_old_one()
    {
        using var client = factory.CreateClient();
        var email = NewEmail();
        await RegisterAsync(client, email);
        var oldCode = factory.Emails.LatestCodeFor(email);
        factory.PendingRegistrations.AllowResendNow(email);

        using var resend = await client.PostAsJsonAsync(RegistrationFlow.Resend, new { email }, _ct);

        resend.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        factory.Emails.SentTo(email).Count.ShouldBe(2);
        var newCode = factory.Emails.LatestCodeFor(email);
        if (newCode != oldCode) // 1/10^6 trùng ngẫu nhiên: khi đó mã cũ = mã mới, bỏ qua kiểm "mã cũ hết tác dụng"
        {
            using var old = await client.PostAsJsonAsync(RegistrationFlow.Verify, new { email, otp = oldCode }, _ct);
            old.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        using var verified = await client.PostAsJsonAsync(RegistrationFlow.Verify, new { email, otp = newCode }, _ct);
        verified.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Resend_without_pending_registration_returns_400_registration_expired()
    {
        using var client = factory.CreateClient();

        using var resend = await client.PostAsJsonAsync(RegistrationFlow.Resend, new { email = NewEmail() }, _ct);

        await ShouldBeProblemAsync(resend, HttpStatusCode.BadRequest, "auth.registration_expired");
    }

    [Fact]
    public async Task Smtp_failure_returns_503_and_keeps_nothing_pending()
    {
        using var client = factory.CreateClient();
        var email = NewEmail();
        factory.Emails.FailNext();

        using var registered = await client.PostAsJsonAsync(RegistrationFlow.Register, new { fullName = "Khách", email, password = _password }, _ct);

        await ShouldBeProblemAsync(registered, HttpStatusCode.ServiceUnavailable, "email.unavailable");
        factory.PendingRegistrations.Contains(email).ShouldBeFalse();

        // Không bị kẹt thời gian chờ: thử lại ngay được.
        using var retry = await client.PostAsJsonAsync(RegistrationFlow.Register, new { fullName = "Khách", email, password = _password }, _ct);
        retry.StatusCode.ShouldBe(HttpStatusCode.Accepted);
    }

    [Fact]
    public async Task Email_taken_while_waiting_for_code_returns_400_on_email_and_no_duplicate()
    {
        using var client = factory.CreateClient();
        var email = NewEmail();
        await RegisterAsync(client, email);
        var code = factory.Emails.LatestCodeFor(email);

        // Trong lúc chờ mã, email được tạo bằng đường khác (vd. đăng nhập Google).
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            (await users.CreateAsync(new AppUser { UserName = email, Email = email, FullName = "Google" })).Succeeded.ShouldBeTrue();
        }

        using var verified = await client.PostAsJsonAsync(RegistrationFlow.Verify, new { email, otp = code }, _ct);

        verified.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var errors = (await verified.Content.ReadFromJsonAsync<JsonElement>(_ct)).GetProperty("errors");
        errors.EnumerateObject().Select(p => p.Name).ShouldBe(["email"]);
    }

    private async Task RegisterAsync(HttpClient client, string email)
    {
        using var response = await client.PostAsJsonAsync(RegistrationFlow.Register, new { fullName = "Khách OTP", email, password = _password }, _ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync(_ct));
    }

    private async Task<AppUser?> FindUserAsync(string email)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>().FindByEmailAsync(email);
    }

    private async Task<JsonElement> ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.ShouldBe(status, await response.Content.ReadAsStringAsync(_ct));
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(_ct);
        problem.GetProperty("code").GetString().ShouldBe(code);
        return problem;
    }

    private static string NewEmail() => $"otp-{Guid.NewGuid():N}@test.local";
}
