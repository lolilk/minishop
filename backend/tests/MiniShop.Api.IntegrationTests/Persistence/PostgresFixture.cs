using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MiniShop.Application.Abstractions;
using MiniShop.Infrastructure.Persistence;
using MiniShop.Infrastructure.Persistence.DomainEvents;
using MiniShop.Infrastructure.Persistence.Interceptors;
using Testcontainers.PostgreSql;

namespace MiniShop.Api.IntegrationTests.Persistence;

/// <summary>Một container PostgreSQL (cùng image với compose) cho cả class test; schema tạo bằng migration thật.</summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17.12-alpine").Build();

    public string ConnectionString => _container.GetConnectionString();

    public FakeClock Clock { get; } = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

    /// <summary>Người dùng hiện tại cho AuditInterceptor; mặc định ẩn danh.</summary>
    public FakeCurrentUser CurrentUser { get; } = new();

    public AppDbContext CreateContext() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseNpgsql(_container.GetConnectionString())
        .AddInterceptors(new AuditInterceptor(Clock, CurrentUser))
        .Options);

    /// <summary>
    /// UnitOfWork như trong app; <paramref name="handlers"/> là nơi resolve <c>IDomainEventHandler&lt;T&gt;</c>
    /// (mặc định: không handler nào — event vẫn được gom và xoá sau commit).
    /// </summary>
    internal static UnitOfWork CreateUnitOfWork(AppDbContext db, IServiceProvider? handlers = null) =>
        new(db, new DomainEventDispatcher(
            handlers ?? new ServiceCollection().BuildServiceProvider(), NullLogger<DomainEventDispatcher>.Instance));

    public async ValueTask InitializeAsync()
    {
        await _container.StartAndWaitUntilReachableAsync();
        await using var db = CreateContext();
        await db.Database.MigrateAsync();
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}

public sealed class FakeClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}

public sealed class FakeCurrentUser : ICurrentUser
{
    public Guid? UserId { get; set; }

    public bool IsAuthenticated => UserId is not null;

    public bool IsInRole(string role) => false;
}
