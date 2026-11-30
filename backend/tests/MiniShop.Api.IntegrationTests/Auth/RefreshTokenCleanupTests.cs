using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MiniShop.Infrastructure.Identity;
using MiniShop.Infrastructure.Persistence;

namespace MiniShop.Api.IntegrationTests.Auth;

/// <summary>
/// Dọn bảng refresh_tokens khi đăng nhập (phát token mới): xoá token của CHÍNH user đó đã hết hạn quá 7 ngày mà family
/// không còn token hiệu lực; giữ token hết hạn gần đây, token của user khác và lịch sử của family còn phiên sống —
/// token cũ của family đó bị dùng lại vẫn kích hoạt reuse detection.
/// </summary>
public sealed class RefreshTokenCleanupTests(AuthApiFactory factory) : IClassFixture<AuthApiFactory>
{
    private const string _password = "Secret@123";
    private const string _cookieName = "ms_refresh";

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Login_purges_own_long_expired_dead_family_tokens_but_keeps_live_family_history_for_reuse_detection()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var (userId, email) = await RegisterAsync(client);
        var (otherUserId, _) = await RegisterAsync(client);
        var now = DateTimeOffset.UtcNow;

        var deadFamily = Guid.CreateVersion7();
        var liveFamily = Guid.CreateVersion7();
        var purged = Token(userId, deadFamily, "purged", now.AddDays(-8), revoked: true);
        var recentlyExpired = Token(userId, Guid.CreateVersion7(), "recent", now.AddDays(-1), revoked: false);
        var liveFamilyOld = Token(userId, liveFamily, "live-old", now.AddDays(-10), revoked: true);
        var liveFamilyCurrent = Token(userId, liveFamily, "live-current", now.AddDays(5), revoked: false);
        var otherUserOld = Token(otherUserId, Guid.CreateVersion7(), "other-old", now.AddDays(-30), revoked: true);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.RefreshTokens.AddRange(purged, recentlyExpired, liveFamilyOld, liveFamilyCurrent, otherUserOld);
            await db.SaveChangesAsync(_ct);
        }

        // Act: đăng nhập → RefreshTokenService.IssueAsync dọn trước khi phát token mới.
        using var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = _password }, _ct);
        login.StatusCode.ShouldBe(HttpStatusCode.OK);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var remaining = await db.RefreshTokens.AsNoTracking().Select(t => t.TokenHash).ToListAsync(_ct);
            remaining.ShouldNotContain(purged.TokenHash);
            remaining.ShouldContain(recentlyExpired.TokenHash);
            remaining.ShouldContain(liveFamilyOld.TokenHash);
            remaining.ShouldContain(liveFamilyCurrent.TokenHash);
            remaining.ShouldContain(otherUserOld.TokenHash);
        }

        // Reuse detection của family còn sống vẫn hoạt động: dùng lại token cũ → 401 và thu hồi token hiện hành.
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/refresh");
        request.Headers.Add("Cookie", $"{_cookieName}=live-old");
        using var reused = await client.SendAsync(request, _ct);
        reused.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var current = await db.RefreshTokens.AsNoTracking().SingleAsync(t => t.TokenHash == liveFamilyCurrent.TokenHash, _ct);
            current.RevokedAt.ShouldNotBeNull();
        }
    }

    private async Task<(Guid UserId, string Email)> RegisterAsync(HttpClient client)
    {
        var email = $"user-{Guid.NewGuid():N}@example.com";
        using var response = await factory.RegisterVerifiedAsync(client, new { fullName = "Khách Dọn Token", email, password = _password }, _ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        await using var stream = await response.Content.ReadAsStreamAsync(_ct);
        using var body = await JsonDocument.ParseAsync(stream, cancellationToken: _ct);
        return (body.RootElement.GetProperty("id").GetGuid(), email);
    }

    private static RefreshToken Token(Guid userId, Guid familyId, string raw, DateTimeOffset expiresAt, bool revoked) => new()
    {
        UserId = userId,
        FamilyId = familyId,
        TokenHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(raw))),
        CreatedAt = expiresAt.AddDays(-7),
        ExpiresAt = expiresAt,
        RevokedAt = revoked ? expiresAt.AddDays(-6) : null,
    };
}
