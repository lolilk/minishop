using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using MiniShop.Application;
using MiniShop.Domain;

namespace MiniShop.Infrastructure;

internal sealed class AuditInterceptor(ICurrentUser user) : SaveChangesInterceptor
{
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var who = user.Email ?? "system";
        foreach (var entry in eventData.Context!.ChangeTracker.Entries<AuditableEntity>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Property(nameof(AuditableEntity.CreatedAt)).CurrentValue = now;
                entry.Property(nameof(AuditableEntity.CreatedBy)).CurrentValue = who;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Property(nameof(AuditableEntity.UpdatedAt)).CurrentValue = now;
                entry.Property(nameof(AuditableEntity.UpdatedBy)).CurrentValue = who;
            }
        }
        return base.SavingChangesAsync(eventData, result, ct);
    }
}
