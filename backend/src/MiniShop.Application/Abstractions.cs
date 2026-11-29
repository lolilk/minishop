using MiniShop.Domain;

namespace MiniShop.Application;

// Port: Application chỉ khai interface, Infrastructure hiện thực (đảo phụ thuộc).
public interface IProductReader
{
    Task<PagedResult<ProductDto>> ListAsync(string? search, int page, int pageSize, CancellationToken ct);
}

public interface IOrderRepository
{
    Task<Order?> GetAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<OrderDto>> ListAsync(CancellationToken ct);
}

public interface IUnitOfWork
{
    Task SaveChangesAsync(CancellationToken ct);
}

public sealed class NotFoundException(string message) : Exception(message);

public sealed record ProductDto(Guid Id, string Name, decimal Price);
public sealed record OrderDto(Guid Id, string Status, decimal Total);
public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);
