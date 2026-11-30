using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MiniShop.Application.Abstractions;
using MiniShop.Infrastructure.Persistence;

namespace MiniShop.Infrastructure.Identity;

/// <summary>
/// Refresh token: 64 byte ngẫu nhiên (CSPRNG) → Base64Url; DB chỉ giữ SHA-256 hex. Xoay vòng mỗi lần refresh, phát
/// hiện dùng lại (reuse) thì thu hồi cả family. Log chỉ có user id/family id, không bao giờ có token hay hash.
/// </summary>
internal sealed partial class RefreshTokenService(
    AppDbContext db,
    IOptions<JwtOptions> options,
    TimeProvider clock,
    ILogger<RefreshTokenService> logger) : IRefreshTokenService
{
    private const int _tokenBytes = 64;

    /// <summary>Giữ token đã hết hạn thêm một thời gian (điều tra/log) trước khi dọn khỏi bảng.</summary>
    private static readonly TimeSpan _expiredRetention = TimeSpan.FromDays(7);

    /// <remarks>
    /// Mỗi lần đăng nhập dọn luôn token cũ của chính user này (một câu DELETE theo lô, dùng index user_id): token hết
    /// hạn quá <see cref="_expiredRetention"/> và family của nó không còn token nào hiệu lực. Family còn phiên sống
    /// được giữ nguyên để token cũ của nó bị dùng lại vẫn kích hoạt reuse detection.
    /// </remarks>
    public async Task<IssuedRefreshToken> IssueAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var cutoff = now - _expiredRetention;
        await db.RefreshTokens
            .Where(t => t.UserId == userId
                        && t.ExpiresAt < cutoff
                        && !db.RefreshTokens.Any(live => live.FamilyId == t.FamilyId
                                                         && live.RevokedAt == null
                                                         && live.ExpiresAt > now))
            .ExecuteDeleteAsync(cancellationToken);

        var (token, record) = NewToken(userId, Guid.CreateVersion7(), now);

        db.RefreshTokens.Add(record);
        await db.SaveChangesAsync(cancellationToken);
        return new IssuedRefreshToken(token, record.ExpiresAt);
    }

    /// <remarks>
    /// Nguyên tử nhờ câu <c>UPDATE … WHERE token_hash = @h AND revoked_at IS NULL</c> trong một transaction cùng với
    /// INSERT token mới. Hai request song song cùng token: request sau bị PostgreSQL chặn ở khoá dòng tới khi request
    /// trước commit, rồi đánh giá lại điều kiện → 0 dòng → coi là reuse và thu hồi family (gồm cả token vừa phát của
    /// request thắng, vì nó đã commit). Chỉ đúng một request nhận được token mới.
    /// </remarks>
    public async Task<RotatedRefreshToken?> RotateAsync(string token, CancellationToken cancellationToken)
    {
        var hash = Hash(token);
        var now = clock.GetUtcNow();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var current = await db.RefreshTokens.AsNoTracking()
            .Where(t => t.TokenHash == hash)
            .Select(t => new { t.UserId, t.FamilyId, t.ExpiresAt, t.RevokedAt })
            .SingleOrDefaultAsync(cancellationToken);

        if (current is null)
        {
            return null;
        }

        if (current.RevokedAt is not null)
        {
            await RevokeReusedFamilyAsync(current.UserId, current.FamilyId, now, transaction, cancellationToken);
            return null;
        }

        if (current.ExpiresAt <= now)
        {
            return null;
        }

        var (newToken, replacement) = NewToken(current.UserId, current.FamilyId, now);

        var claimed = await db.RefreshTokens
            .Where(t => t.TokenHash == hash && t.RevokedAt == null)
            .ExecuteUpdateAsync(
                s => s.SetProperty(t => t.RevokedAt, now).SetProperty(t => t.ReplacedByHash, replacement.TokenHash),
                cancellationToken);

        if (claimed == 0)
        {
            // Thua cuộc đua: token vừa bị một request khác dùng → cũng là dùng lại.
            await RevokeReusedFamilyAsync(current.UserId, current.FamilyId, now, transaction, cancellationToken);
            return null;
        }

        db.RefreshTokens.Add(replacement);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new RotatedRefreshToken(current.UserId, new IssuedRefreshToken(newToken, replacement.ExpiresAt));
    }

    public async Task RevokeFamilyAsync(string token, CancellationToken cancellationToken)
    {
        var hash = Hash(token);
        var now = clock.GetUtcNow();

        // Một câu UPDATE: family_id lấy từ subquery theo hash; token lạ → subquery rỗng → 0 dòng.
        var family = db.RefreshTokens.Where(t => t.TokenHash == hash).Select(t => t.FamilyId);
        await db.RefreshTokens
            .Where(t => family.Contains(t.FamilyId) && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), cancellationToken);
    }

    /// <summary>SHA-256 của token, hex chữ thường (64 ký tự) — khoá tra cứu khi refresh/đăng xuất.</summary>
    internal static string Hash(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private (string Token, RefreshToken Record) NewToken(Guid userId, Guid familyId, DateTimeOffset now)
    {
        var token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(_tokenBytes));
        var record = new RefreshToken
        {
            UserId = userId,
            FamilyId = familyId,
            TokenHash = Hash(token),
            CreatedAt = now,
            ExpiresAt = now.AddDays(options.Value.RefreshTokenDays),
        };
        return (token, record);
    }

    private async Task RevokeReusedFamilyAsync(
        Guid userId,
        Guid familyId,
        DateTimeOffset now,
        IDbContextTransaction transaction,
        CancellationToken cancellationToken)
    {
        var revoked = await db.RefreshTokens
            .Where(t => t.FamilyId == familyId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        LogReuseDetected(logger, userId, familyId, revoked);
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Refresh token reuse detected for user {UserId}; revoked {RevokedCount} token(s) of family {FamilyId}")]
    private static partial void LogReuseDetected(ILogger logger, Guid userId, Guid familyId, int revokedCount);
}
