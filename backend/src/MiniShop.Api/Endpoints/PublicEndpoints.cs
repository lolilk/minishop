using Mediator;
using MiniShop.Application;

namespace MiniShop.Api.Endpoints;

public sealed record AuthResponse(string AccessToken, DateTimeOffset ExpiresAt, UserDto User);

internal static class PublicEndpoints
{
    private const string RefreshCookie = "minishop_refresh";

    public static void MapPublicEndpoints(this RouteGroupBuilder api)
    {
        var catalog = api.MapGroup("").WithTags("Catalog");
        catalog.MapGet("/products", async (string? search, Guid? categoryId, string? sort, int? page, int? pageSize,
                ISender sender, CancellationToken ct) =>
            TypedResults.Ok(await sender.Send(new GetProductsQuery(search, categoryId, sort ?? "name", page ?? 1, pageSize ?? 12), ct)))
            .WithName("GetProducts");
        catalog.MapGet("/products/{id:guid}", async (Guid id, ISender sender, CancellationToken ct) =>
            TypedResults.Ok(await sender.Send(new GetProductQuery(id), ct))).WithName("GetProduct");
        catalog.MapGet("/categories", async (ISender sender, CancellationToken ct) =>
            TypedResults.Ok(await sender.Send(new GetCategoriesQuery(), ct))).WithName("GetCategories");

        var auth = api.MapGroup("/auth").WithTags("Auth");
        auth.MapPost("/register", async (RegisterCommand body, ISender sender, CancellationToken ct) =>
            TypedResults.Created("/api/v1/auth/me", await sender.Send(body, ct))).WithName("Register");
        auth.MapPost("/login", async (LoginCommand body, ISender sender, HttpContext http, CancellationToken ct) =>
            TypedResults.Ok(WithCookie(http, await sender.Send(body, ct)))).WithName("Login");
        auth.MapPost("/refresh", async (ISender sender, HttpContext http, CancellationToken ct) =>
        {
            var token = http.Request.Cookies[RefreshCookie] ?? throw new UnauthorizedException("Phiên đăng nhập đã hết hạn.");
            return TypedResults.Ok(WithCookie(http, await sender.Send(new RefreshTokenCommand(token), ct)));
        }).WithName("Refresh");
        auth.MapPost("/logout", async (ISender sender, HttpContext http, CancellationToken ct) =>
        {
            await sender.Send(new LogoutCommand(http.Request.Cookies[RefreshCookie]), ct);
            http.Response.Cookies.Delete(RefreshCookie, CookieOptions(DateTimeOffset.UnixEpoch));
            return TypedResults.NoContent();
        }).WithName("Logout");
        auth.MapGet("/me", async (ISender sender, CancellationToken ct) => TypedResults.Ok(await sender.Send(new GetMeQuery(), ct)))
            .RequireAuthorization().WithName("GetMe");
    }

    /// <summary>Refresh token chỉ đi trong cookie HttpOnly + Secure + SameSite (JS không đọc được); access token trả trong body.</summary>
    private static AuthResponse WithCookie(HttpContext http, AuthResult result)
    {
        http.Response.Cookies.Append(RefreshCookie, result.RefreshToken, CookieOptions(result.RefreshTokenExpiresAt));
        return new AuthResponse(result.AccessToken, result.AccessTokenExpiresAt, result.User);
    }

    private static CookieOptions CookieOptions(DateTimeOffset expires) => new()
    {
        HttpOnly = true,
        Secure = true, // trình duyệt vẫn gửi qua http://localhost
        SameSite = SameSiteMode.Strict,
        Path = "/api/v1/auth",
        Expires = expires,
    };
}
