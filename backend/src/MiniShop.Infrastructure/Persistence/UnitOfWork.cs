using Microsoft.EntityFrameworkCore;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;
using MiniShop.Domain.Common;
using MiniShop.Infrastructure.Persistence.DomainEvents;
using Npgsql;

namespace MiniShop.Infrastructure.Persistence;

/// <summary>
/// Một <c>SaveChangesAsync</c> của EF Core = một transaction, nên không cần mở transaction tường minh.
/// Vi phạm unique/khoá ngoại được dịch sang <see cref="PersistenceConflictException"/> để handler (không biết Npgsql)
/// đổi thành lỗi nghiệp vụ 409 thay vì 500. Domain event (N2) chỉ được dispatch SAU khi commit thành công.
/// </summary>
internal sealed class UnitOfWork(AppDbContext db, DomainEventDispatcher dispatcher) : IUnitOfWork
{
    public async Task<int> SaveChangesAsync(CancellationToken cancellationToken)
    {
        // Gom TRƯỚC khi lưu: sau SaveChanges entity bị xoá cứng đã Detached, không còn trong ChangeTracker.
        var aggregates = db.ChangeTracker.Entries<IHasDomainEvents>()
            .Select(entry => entry.Entity)
            .Where(aggregate => aggregate.DomainEvents.Count > 0)
            .ToList();

        var affected = await SaveAsync(cancellationToken); // lỗi → ném ra, event còn nguyên, không dispatch

        // Xoá khỏi aggregate TRƯỚC khi chạy handler: handler gọi lại SaveChangesAsync thì không phát lặp event cũ.
        var domainEvents = aggregates.SelectMany(aggregate => aggregate.DomainEvents).ToList();
        aggregates.ForEach(aggregate => aggregate.ClearDomainEvents());

        // Đã commit: client ngắt kết nối không được làm mất phản ứng với thay đổi đã lưu → không dùng token của request.
        await dispatcher.DispatchAsync(domainEvents, CancellationToken.None);
        return affected;
    }

    private async Task<int> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ForeignKeyViolation,
        } postgres)
        {
            var kind = postgres.SqlState == PostgresErrorCodes.UniqueViolation
                ? PersistenceConflictKind.UniqueViolation
                : PersistenceConflictKind.ForeignKeyViolation;
            throw new PersistenceConflictException(kind, postgres.ConstraintName, ex);
        }
    }
}
