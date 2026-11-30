namespace MiniShop.Domain.Common;

/// <summary>Trường audit — Domain chỉ khai báo; Infrastructure (SaveChangesInterceptor) tự điền.</summary>
public interface IAuditable
{
    DateTimeOffset CreatedAt { get; }
    Guid? CreatedBy { get; }
    DateTimeOffset? UpdatedAt { get; }
    Guid? UpdatedBy { get; }
}
