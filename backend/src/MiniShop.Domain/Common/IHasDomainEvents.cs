namespace MiniShop.Domain.Common;

/// <summary>
/// Mặt không generic của <see cref="AggregateRoot{TId}"/>: cho Infrastructure gom event từ mọi aggregate đang được track
/// mà không cần biết kiểu khoá <c>TId</c>.
/// </summary>
public interface IHasDomainEvents
{
    IReadOnlyCollection<IDomainEvent> DomainEvents { get; }

    void ClearDomainEvents();
}
