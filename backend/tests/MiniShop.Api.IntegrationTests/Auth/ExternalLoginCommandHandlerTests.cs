using MiniShop.Application.Abstractions;
using MiniShop.Application.Features.Auth.Commands;

namespace MiniShop.Api.IntegrationTests.Auth;

/// <summary>
/// N11 — bảng quy tắc đăng nhập Google của <see cref="ExternalLoginCommandHandler"/> (không DB): kho người dùng giả
/// ghi lại việc tạo tài khoản / gắn login để kiểm cả "đã làm gì" lẫn "KHÔNG làm gì" ở nhánh từ chối.
/// </summary>
public sealed class ExternalLoginCommandHandlerTests
{
    private const string _provider = "Google";
    private const string _sub = "google-sub-123";

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Unknown_email_creates_a_customer_with_normalized_email_and_google_name()
    {
        var identity = new FakeIdentity();
        var refreshTokens = new FakeRefreshTokens();

        var result = await Handle(identity, refreshTokens, Command(email: "  New.User@Gmail.COM ", verified: true, name: "  Nguyễn Văn A "));

        result.Failure.ShouldBeNull();
        var created = identity.Created.ShouldHaveSingleItem();
        created.Email.ShouldBe("new.user@gmail.com");
        created.FullName.ShouldBe("Nguyễn Văn A");
        created.EmailConfirmed.ShouldBeTrue();
        created.Login.ShouldBe(new ExternalLogin(_provider, _sub));
        result.User!.Id.ShouldBe(identity.CreatedUserId);
        result.RefreshToken!.Token.ShouldBe("refresh-" + identity.CreatedUserId);
        refreshTokens.IssuedFor.ShouldBe([identity.CreatedUserId]);
    }

    [Fact]
    public async Task Unknown_email_without_verification_still_creates_account_but_not_confirmed()
    {
        var identity = new FakeIdentity();

        var result = await Handle(identity, new FakeRefreshTokens(), Command(email: "a@example.com", verified: false));

        result.Failure.ShouldBeNull();
        identity.Created.ShouldHaveSingleItem().EmailConfirmed.ShouldBeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Missing_email_fails_without_creating_anything(string? email)
    {
        var identity = new FakeIdentity();
        var refreshTokens = new FakeRefreshTokens();

        var result = await Handle(identity, refreshTokens, Command(email: email, verified: true));

        result.Failure.ShouldBe(ExternalLoginFailure.Failed);
        identity.Created.ShouldBeEmpty();
        refreshTokens.IssuedFor.ShouldBeEmpty();
    }

    [Fact]
    public async Task Losing_the_creation_race_fails_without_issuing_a_token()
    {
        var identity = new FakeIdentity { CreateSucceeds = false };
        var refreshTokens = new FakeRefreshTokens();

        var result = await Handle(identity, refreshTokens, Command(email: "race@example.com", verified: true));

        result.Failure.ShouldBe(ExternalLoginFailure.Failed);
        refreshTokens.IssuedFor.ShouldBeEmpty();
    }

    [Fact]
    public async Task Verified_email_of_existing_customer_links_google_to_that_account()
    {
        var customer = Account(isCustomer: true);
        var identity = new FakeIdentity { ByEmail = customer };
        var refreshTokens = new FakeRefreshTokens();

        var result = await Handle(identity, refreshTokens, Command(email: "Customer@Example.com", verified: true));

        result.Failure.ShouldBeNull();
        result.User.ShouldBe(customer.User);
        identity.EmailLookups.ShouldBe(["customer@example.com"]);
        identity.Linked.ShouldBe([(customer.User.Id, new ExternalLogin(_provider, _sub))]);
        identity.Created.ShouldBeEmpty();
        refreshTokens.IssuedFor.ShouldBe([customer.User.Id]);
    }

    [Fact]
    public async Task Unverified_email_of_existing_customer_is_rejected_without_linking()
    {
        var identity = new FakeIdentity { ByEmail = Account(isCustomer: true) };
        var refreshTokens = new FakeRefreshTokens();

        var result = await Handle(identity, refreshTokens, Command(email: "customer@example.com", verified: false));

        result.Failure.ShouldBe(ExternalLoginFailure.Failed);
        identity.Linked.ShouldBeEmpty();
        refreshTokens.IssuedFor.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Email_of_an_admin_account_is_not_allowed_whatever_the_verification(bool verified)
    {
        var identity = new FakeIdentity { ByEmail = Account(isAdmin: true, isCustomer: false) };
        var refreshTokens = new FakeRefreshTokens();

        var result = await Handle(identity, refreshTokens, Command(email: "admin@minishop.local", verified: verified));

        result.Failure.ShouldBe(ExternalLoginFailure.NotAllowed);
        identity.Linked.ShouldBeEmpty();
        identity.Created.ShouldBeEmpty();
        refreshTokens.IssuedFor.ShouldBeEmpty();
    }

    [Fact]
    public async Task Account_with_both_admin_and_customer_roles_is_not_allowed()
    {
        var identity = new FakeIdentity { ByEmail = Account(isAdmin: true, isCustomer: true) };

        var result = await Handle(identity, new FakeRefreshTokens(), Command(email: "both@example.com", verified: true));

        result.Failure.ShouldBe(ExternalLoginFailure.NotAllowed);
    }

    [Fact]
    public async Task Locked_out_customer_found_by_email_is_rejected_without_linking()
    {
        var identity = new FakeIdentity { ByEmail = Account(isCustomer: true, isLockedOut: true) };
        var refreshTokens = new FakeRefreshTokens();

        var result = await Handle(identity, refreshTokens, Command(email: "locked@example.com", verified: true));

        result.Failure.ShouldBe(ExternalLoginFailure.LockedOut);
        identity.Linked.ShouldBeEmpty();
        refreshTokens.IssuedFor.ShouldBeEmpty();
    }

    [Fact]
    public async Task Failing_to_link_fails_without_issuing_a_token()
    {
        var identity = new FakeIdentity { ByEmail = Account(isCustomer: true), LinkSucceeds = false };
        var refreshTokens = new FakeRefreshTokens();

        var result = await Handle(identity, refreshTokens, Command(email: "customer@example.com", verified: true));

        result.Failure.ShouldBe(ExternalLoginFailure.Failed);
        refreshTokens.IssuedFor.ShouldBeEmpty();
    }

    [Fact]
    public async Task Already_linked_login_signs_in_by_provider_key_even_when_email_changed()
    {
        var customer = Account(isCustomer: true);
        var identity = new FakeIdentity { ByLogin = customer };
        var refreshTokens = new FakeRefreshTokens();

        // Email Google đã đổi và chưa xác minh: tài khoản vẫn tìm theo (provider, sub), không đụng tới email.
        var result = await Handle(identity, refreshTokens, Command(email: "changed@example.com", verified: false));

        result.Failure.ShouldBeNull();
        result.User.ShouldBe(customer.User);
        identity.LoginLookups.ShouldBe([new ExternalLogin(_provider, _sub)]);
        identity.EmailLookups.ShouldBeEmpty();
        identity.Linked.ShouldBeEmpty();
        identity.Created.ShouldBeEmpty();
        refreshTokens.IssuedFor.ShouldBe([customer.User.Id]);
    }

    [Theory]
    [InlineData(true, false, ExternalLoginFailure.NotAllowed)]
    [InlineData(false, true, ExternalLoginFailure.LockedOut)]
    public async Task Already_linked_login_still_enforces_admin_and_lockout(bool isAdmin, bool isLockedOut, ExternalLoginFailure expected)
    {
        var identity = new FakeIdentity { ByLogin = Account(isAdmin: isAdmin, isCustomer: !isAdmin, isLockedOut: isLockedOut) };
        var refreshTokens = new FakeRefreshTokens();

        var result = await Handle(identity, refreshTokens, Command(email: "x@example.com", verified: true));

        result.Failure.ShouldBe(expected);
        refreshTokens.IssuedFor.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("  Trần Thị B  ", "b@example.com", "Trần Thị B")]
    [InlineData(null, "khach.hang@example.com", "khach.hang")]
    [InlineData("   ", "c@example.com", "c")]
    public void Full_name_comes_from_google_or_falls_back_to_the_email_local_part(string? name, string email, string expected) =>
        ExternalLoginCommandHandler.FullNameOf(name, email).ShouldBe(expected);

    [Fact]
    public void Full_name_longer_than_the_column_is_truncated()
    {
        var name = new string('a', RegisterCommand.FullNameMaxLength + 20);

        ExternalLoginCommandHandler.FullNameOf(name, "a@example.com").Length.ShouldBe(RegisterCommand.FullNameMaxLength);
    }

    [Fact]
    public void Command_and_result_never_print_personal_data_or_tokens()
    {
        var command = Command(email: "secret@example.com", verified: true, name: "Tên Riêng");
        var result = ExternalLoginResult.Success(
            new AuthenticatedUser(Guid.CreateVersion7(), "secret@example.com", "Tên Riêng", ["Customer"]),
            new IssuedRefreshToken("raw-refresh-token", DateTimeOffset.UnixEpoch));

        command.ToString().ShouldNotContain("secret@example.com");
        command.ToString().ShouldNotContain(_sub);
        result.ToString().ShouldNotContain("raw-refresh-token");
    }

    private ValueTask<ExternalLoginResult> Handle(FakeIdentity identity, FakeRefreshTokens refreshTokens, ExternalLoginCommand command) =>
        new ExternalLoginCommandHandler(identity, refreshTokens).Handle(command, _ct);

    private static ExternalLoginCommand Command(string? email, bool verified, string? name = "Khách Google") =>
        new(_provider, _sub, email, verified, name);

    private static UserAccount Account(bool isAdmin = false, bool isCustomer = false, bool isLockedOut = false)
    {
        string[] roles = [.. new[] { isAdmin ? "Admin" : null, isCustomer ? "Customer" : null }.OfType<string>()];
        return new UserAccount(
            new AuthenticatedUser(Guid.CreateVersion7(), "existing@example.com", "Đã Có", roles),
            isAdmin, isCustomer, isLockedOut);
    }

    private sealed class FakeIdentity : IIdentityService
    {
        public UserAccount? ByLogin { get; init; }
        public UserAccount? ByEmail { get; init; }
        public bool CreateSucceeds { get; init; } = true;
        public bool LinkSucceeds { get; init; } = true;
        public Guid CreatedUserId { get; } = Guid.CreateVersion7();

        public List<ExternalLogin> LoginLookups { get; } = [];
        public List<string> EmailLookups { get; } = [];
        public List<NewExternalCustomer> Created { get; } = [];
        public List<(Guid UserId, ExternalLogin Login)> Linked { get; } = [];

        public Task<UserAccount?> FindByExternalLoginAsync(string provider, string providerKey, CancellationToken cancellationToken)
        {
            LoginLookups.Add(new ExternalLogin(provider, providerKey));
            return Task.FromResult(ByLogin);
        }

        public Task<UserAccount?> FindByEmailAsync(string email, CancellationToken cancellationToken)
        {
            EmailLookups.Add(email);
            return Task.FromResult(ByEmail);
        }

        public Task<bool> AddExternalLoginAsync(Guid userId, ExternalLogin login, CancellationToken cancellationToken)
        {
            if (LinkSucceeds)
            {
                Linked.Add((userId, login));
            }

            return Task.FromResult(LinkSucceeds);
        }

        public Task<AuthenticatedUser?> CreateExternalCustomerAsync(NewExternalCustomer customer, CancellationToken cancellationToken)
        {
            Created.Add(customer);
            return Task.FromResult(CreateSucceeds
                ? new AuthenticatedUser(CreatedUserId, customer.Email, customer.FullName, ["Customer"])
                : null);
        }

        public Task<bool> IsEmailTakenAsync(string email, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<string>> ValidatePasswordAsync(string password, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public string HashPassword(string password) => throw new NotSupportedException();

        public Task<RegistrationResult> RegisterCustomerAsync(NewCustomer customer, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AuthenticatedUser?> CheckCredentialsAsync(string email, string password, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AuthenticatedUser?> FindUserAsync(Guid userId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class FakeRefreshTokens : IRefreshTokenService
    {
        public List<Guid> IssuedFor { get; } = [];

        public Task<IssuedRefreshToken> IssueAsync(Guid userId, CancellationToken cancellationToken)
        {
            IssuedFor.Add(userId);
            return Task.FromResult(new IssuedRefreshToken("refresh-" + userId, DateTimeOffset.UnixEpoch.AddDays(7)));
        }

        public Task<RotatedRefreshToken?> RotateAsync(string token, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task RevokeFamilyAsync(string token, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
