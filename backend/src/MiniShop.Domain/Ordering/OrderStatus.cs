namespace MiniShop.Domain.Ordering;

/// <summary>Trạng thái đơn: New → Confirmed → Completed, hoặc New → Cancelled.</summary>
public enum OrderStatus
{
    New = 0,
    Confirmed = 1,
    Completed = 2,
    Cancelled = 3,
}
