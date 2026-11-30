using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;
using MiniShop.Application.Features.Auth.Commands;

namespace MiniShop.Api.IntegrationTests.Auth;

/// <summary>
/// Nhánh "user không còn tồn tại" của refresh (qua HTTP khó dựng vì xoá user thì FK cascade xoá luôn refresh token):
/// phải ném 401 và thu hồi family vừa xoay vòng, không phát access token.
/// </summary>
public sealed class RefreshTokenCommandHandlerTests
{
    private static readonly Guid _userId = Guid.CreateVersion7();

    [Fact]
    public async Task Missing_user_fails_with_invalid_refresh_token_and_revokes_the_rotated_family()
    {
        var refreshTokens = new FakeRefreshTokens();
        var tokens = new FakeTokens();
        var handler = new RefreshTokenCommandHandler(new FakeIdentity(user: null), tokens, refreshTokens);

        var ex = await Should.ThrowAsync<AuthenticationFailedException>(async () =>
            await handler.Handle(new RefreshTokenCommand("old-token"), TestContext.Current.CancellationToken));

        ex.Code.ShouldBe(AuthenticationFailedException.InvalidRefreshToken);
        refreshTokens.RevokedFamilies.ShouldBe(["rotated-token"]);
        tokens.Issued.ShouldBe(0);
    }

    [Fact]
    public async Task Existing_user_gets_a_new_access_token_without_revoking()
    {
        var refreshTokens = new FakeRefreshTokens();
        var tokens = new FakeTokens();
        var user = new AuthenticatedUser(_userId, "a@example.com", "A", ["Customer"]);
        var handler = new RefreshTokenCommandHandler(new FakeIdentity(user), tokens, refreshTokens);

        var result = await handler.Handle(new RefreshTokenCommand("old-token"), TestContext.Current.CancellationToken);

        result.User.ShouldBe(user);
        result.RefreshToken.Token.ShouldBe("rotated-token");
        refreshTokens.RevokedFamilies.ShouldBeEmpty();
        tokens.Issued.ShouldBe(1);
    }

    private sealed class FakeIdentity(AuthenticatedUser? user) : IIdentityService
    {
        public Task<AuthenticatedUser?> FindUserAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult(user);

        public Task<bool> IsEmailTakenAsync(string email, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<string>> ValidatePasswordAsync(string password, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public string HashPassword(string password) => throw new NotSupportedException();

        public Task<RegistrationResult> RegisterCustomerAsync(NewCustomer customer, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AuthenticatedUser?> CheckCredentialsAsync(string email, string password, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<UserAccount?> FindByExternalLoginAsync(string provider, string providerKey, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<UserAccount?> FindByEmailAsync(string email, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> AddExternalLoginAsync(Guid userId, ExternalLogin login, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AuthenticatedUser?> CreateExternalCustomerAsync(NewExternalCustomer customer, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class FakeRefreshTokens : IRefreshTokenService
    {
        public List<string> RevokedFamilies { get; } = [];

        public Task<RotatedRefreshToken?> RotateAsync(string token, CancellationToken cancellationToken) =>
            Task.FromResult<RotatedRefreshToken?>(
                new RotatedRefreshToken(_userId, new IssuedRefreshToken("rotated-token", DateTimeOffset.UtcNow.AddDays(7))));

        public Task RevokeFamilyAsync(string token, CancellationToken cancellationToken)
        {
            RevokedFamilies.Add(token);
            return Task.CompletedTask;
        }

        public Task<IssuedRefreshToken> IssueAsync(Guid userId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class FakeTokens : ITokenService
    {
        public int Issued { get; private set; }

        public AccessToken CreateAccessToken(AuthenticatedUser user)
        {
            Issued++;
            return new AccessToken("access", DateTimeOffset.UtcNow.AddMinutes(15));
        }
    }
}
