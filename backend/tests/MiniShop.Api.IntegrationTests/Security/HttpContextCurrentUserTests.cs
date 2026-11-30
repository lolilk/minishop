using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using MiniShop.Api.Security;

namespace MiniShop.Api.IntegrationTests.Security;

/// <summary>
/// ICurrentUser đọc id từ claim <c>sub</c> và role từ claim <c>role</c> (JwtBearer: MapInboundClaims = false,
/// RoleClaimType = "role"). Luồng HTTP thật được kiểm ở <c>AuthorizationTests</c> (probe whoami).
/// </summary>
public sealed class HttpContextCurrentUserTests
{
    private static readonly Guid _userId = Guid.CreateVersion7();

    [Fact]
    public void UserId_is_read_from_sub_claim_of_authenticated_user()
    {
        var user = CurrentUserFor(Authenticated(new Claim("sub", _userId.ToString())));

        user.UserId.ShouldBe(_userId);
        user.IsAuthenticated.ShouldBeTrue();
    }

    [Fact]
    public void Mapped_name_identifier_claim_is_not_used_as_user_id()
    {
        // MapInboundClaims = false: chỉ "sub" là nguồn id; claim URI dài (nếu có) không được dùng thay.
        var user = CurrentUserFor(Authenticated(new Claim(ClaimTypes.NameIdentifier, _userId.ToString())));

        user.UserId.ShouldBeNull();
        user.IsAuthenticated.ShouldBeFalse();
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public void Invalid_sub_claim_is_anonymous(string sub)
    {
        var user = CurrentUserFor(Authenticated(new Claim("sub", sub), new Claim("role", "Admin")));

        user.UserId.ShouldBeNull();
        user.IsAuthenticated.ShouldBeFalse();
        user.IsInRole("Admin").ShouldBeFalse();
    }

    [Fact]
    public void IsInRole_reads_role_claims()
    {
        var user = CurrentUserFor(Authenticated(new Claim("sub", _userId.ToString()), new Claim("role", "Customer")));

        user.IsInRole("Customer").ShouldBeTrue();
        user.IsInRole("Admin").ShouldBeFalse();
    }

    [Fact]
    public void Unauthenticated_identity_is_anonymous_even_with_claims()
    {
        var user = CurrentUserFor(new ClaimsIdentity([new Claim("sub", _userId.ToString()), new Claim("role", "Admin")]));

        user.UserId.ShouldBeNull();
        user.IsAuthenticated.ShouldBeFalse();
        user.IsInRole("Admin").ShouldBeFalse();
    }

    [Fact]
    public void Without_http_context_user_is_anonymous()
    {
        var user = new HttpContextCurrentUser(new HttpContextAccessor());

        user.UserId.ShouldBeNull();
        user.IsAuthenticated.ShouldBeFalse();
        user.IsInRole("Admin").ShouldBeFalse();
    }

    // Cùng NameClaimType/RoleClaimType mà JwtBearer dùng.
    private static ClaimsIdentity Authenticated(params Claim[] claims) => new(claims, "Bearer", "sub", "role");

    private static HttpContextCurrentUser CurrentUserFor(ClaimsIdentity identity) =>
        new(new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } });
}
