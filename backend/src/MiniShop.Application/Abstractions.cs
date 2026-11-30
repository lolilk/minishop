using MiniShop.Domain;

namespace MiniShop.Application;

public static class Roles
{
    public const string Admin = "Admin";
    public const string Customer = "Customer";
}

/// <summary>Người đang gọi API (Api đọc từ JWT). Dùng cho phân quyền "đơn của chính mình" và audit.</summary>
public interface ICurrentUser
{
    Guid? UserId { get; }
    string? Email { get; }
}

public interface ICatalogReader
{
    Task<PagedResult<ProductSummaryDto>> ListAsync(ProductFilter filter, CancellationToken ct);
    Task<ProductDetailDto?> GetAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<CategoryDto>> ListCategoriesAsync(CancellationToken ct);
    Task<PagedResult<AdminProductDto>> ListForAdminAsync(string? search, int page, int pageSize, CancellationToken ct);
}

/// <summary>Xoá cache danh mục/sản phẩm theo tag khi admin sửa (đề BE#11).</summary>
public interface ICatalogCache
{
    Task InvalidateAsync(CancellationToken ct);
}

public interface ICategoryRepository
{
    Task<Category?> GetAsync(Guid id, CancellationToken ct);
    Task<bool> NameExistsAsync(string name, Guid? exceptId, CancellationToken ct);
    Task<bool> HasProductsAsync(Guid id, CancellationToken ct);
    void Add(Category category);
    void Remove(Category category);
}

public interface IProductRepository
{
    Task<Product?> GetAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<Product>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct);
    void Add(Product product);
}

public interface IOrderRepository
{
    Task<Order?> GetAsync(Guid id, CancellationToken ct);
    Task<Order?> GetForCustomerAsync(Guid id, Guid customerId, CancellationToken ct);
    void Add(Order order);
}

public interface IOrderReader
{
    Task<PagedResult<OrderSummaryDto>> ListAsync(Guid? customerId, OrderStatus? status, int page, int pageSize, CancellationToken ct);
    Task<OrderDetailDto?> GetAsync(Guid id, Guid? customerId, CancellationToken ct);
}

/// <summary>Giỏ hàng: productId → số lượng, lưu Redis có thời hạn (đề BE#11).</summary>
public interface ICartStore
{
    Task<Dictionary<Guid, int>> GetAsync(Guid userId, CancellationToken ct);
    Task SaveAsync(Guid userId, Dictionary<Guid, int> items, CancellationToken ct);
    Task ClearAsync(Guid userId, CancellationToken ct);
}

public interface IImageStorage
{
    Task<string> SaveAsync(Stream content, string extension, CancellationToken ct);
}

/// <summary>Đăng ký, đăng nhập, refresh, đăng xuất: Infrastructure hiện thực bằng ASP.NET Core Identity + JWT.</summary>
public interface IAuthService
{
    Task<UserDto> RegisterAsync(string fullName, Email email, string password, CancellationToken ct);
    Task<AuthResult> LoginAsync(Email email, string password, CancellationToken ct);
    Task<AuthResult> RefreshAsync(string refreshToken, CancellationToken ct);
    Task LogoutAsync(string? refreshToken, CancellationToken ct);
    Task<UserDto?> GetUserAsync(Guid userId, CancellationToken ct);
}

public interface IUnitOfWork
{
    Task SaveChangesAsync(CancellationToken ct);
}

public sealed class NotFoundException(string message) : Exception(message);

public sealed class UnauthorizedException(string message) : Exception(message);

public sealed record ProductFilter(string? Search, Guid? CategoryId, string Sort, int Page, int PageSize);
public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);
public sealed record CategoryDto(Guid Id, string Name);
public sealed record ProductSummaryDto(Guid Id, string Name, decimal Price, string? ImageUrl, Guid CategoryId, string CategoryName);
public sealed record ProductDetailDto(
    Guid Id, string Name, string Description, decimal Price, string? ImageUrl, Guid CategoryId, string CategoryName);
public sealed record AdminProductDto(
    Guid Id, string Name, string Description, decimal Price, string? ImageUrl, Guid CategoryId, string CategoryName, bool IsHidden);
public sealed record CartLineDto(
    Guid ProductId, string Name, decimal UnitPrice, int Quantity, decimal LineTotal, string? ImageUrl, bool Available);
public sealed record CartDto(IReadOnlyList<CartLineDto> Lines, decimal Total);
public sealed record OrderSummaryDto(Guid Id, DateTimeOffset CreatedAt, string Status, decimal Total, string RecipientName);
public sealed record OrderItemDto(Guid ProductId, string ProductName, decimal UnitPrice, int Quantity, decimal LineTotal);
public sealed record OrderDetailDto(
    Guid Id, DateTimeOffset CreatedAt, string Status, decimal Total,
    string RecipientName, string Phone, string Address, IReadOnlyList<OrderItemDto> Items);
public sealed record CreatedDto(Guid Id);
public sealed record UserDto(Guid Id, string Email, string FullName, IReadOnlyList<string> Roles);
public sealed record AuthResult(
    string AccessToken, DateTimeOffset AccessTokenExpiresAt, string RefreshToken, DateTimeOffset RefreshTokenExpiresAt, UserDto User);
