namespace MiniShop.Application.Common;

/// <summary>
/// Múi giờ cố định của shop (ADR-0005): mọi khái niệm "ngày" nghiệp vụ (vd. thống kê đơn theo ngày) tính theo giờ Việt
/// Nam, không theo giờ máy chủ (container chạy UTC) hay giờ trình duyệt. Frontend định dạng ngày giờ cũng dùng cùng
/// múi giờ này (<c>order-format.ts</c>).
/// </summary>
public static class ShopTimeZone
{
    /// <summary>Id IANA — dùng được cả ở .NET (Linux/ICU) lẫn PostgreSQL (<c>AT TIME ZONE</c>).</summary>
    public const string Id = "Asia/Ho_Chi_Minh";

    /// <summary>
    /// Việt Nam cố định UTC+7, không có giờ mùa hè từ 1975. Nếu máy thiếu tzdata thì dùng múi tự tạo cùng offset để
    /// kết quả không đổi (chỉ ảnh hưởng ngày trước 1975 — không có đơn nào).
    /// </summary>
    public static TimeZoneInfo Info { get; } = Resolve();

    /// <summary>Hôm nay theo giờ shop.</summary>
    public static DateOnly Today(TimeProvider clock) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), Info).DateTime);

    /// <summary>Thời điểm 00:00 của <paramref name="date"/> theo giờ shop, quy về UTC (offset 0, Npgsql yêu cầu).</summary>
    public static DateTimeOffset StartOfDayUtc(DateOnly date)
    {
        var local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, Info.GetUtcOffset(local)).ToUniversalTime();
    }

    private static TimeZoneInfo Resolve()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(Id);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.CreateCustomTimeZone(Id, TimeSpan.FromHours(7), Id, Id);
        }
    }
}
