namespace MiniShop.Domain.Common;

/// <summary>Entity xoá mềm: không xoá dòng khỏi DB, chỉ đánh dấu. Infrastructure lọc bằng query filter.</summary>
public interface ISoftDeletable
{
    bool IsDeleted { get; }
}
