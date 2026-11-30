using MiniShop.Api.IntegrationTests.Persistence;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;
using MiniShop.Application.Features.Orders;
using MiniShop.Application.Features.Orders.Queries;

namespace MiniShop.Api.IntegrationTests.Orders;

/// <summary>
/// N10 — Unit test thuần (không container): validator, khoảng mặc định theo giờ shop, lấp ngày trống, chia ngày theo
/// Asia/Ho_Chi_Minh (UTC+7).
/// </summary>
public sealed class DailyOrderStatsQueryTests
{
    // 2026-11-26 17:30Z = 2026-11-27 00:30 giờ VN → "hôm nay" của shop đã là 27/11 dù UTC vẫn là 26/11.
    private static readonly FakeClock _clock = new(new DateTimeOffset(2026, 11, 26, 17, 30, 0, TimeSpan.Zero));
    private static readonly DateOnly _shopToday = new(2026, 11, 27);

    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    // ── Giờ shop ────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Shop_today_follows_vietnam_time_not_utc() => ShopTimeZone.Today(_clock).ShouldBe(_shopToday);

    [Fact]
    public void Start_of_shop_day_is_17h_utc_of_the_previous_day()
    {
        var start = ShopTimeZone.StartOfDayUtc(new DateOnly(2026, 11, 27));

        start.ShouldBe(new DateTimeOffset(2026, 11, 26, 17, 0, 0, TimeSpan.Zero));
        start.Offset.ShouldBe(TimeSpan.Zero); // Npgsql chỉ nhận DateTimeOffset offset 0 cho timestamptz
    }

    // ── Khoảng mặc định ─────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(null, null, "2026-10-29", "2026-11-27")]           // 30 ngày gần nhất, tính cả hôm nay
    [InlineData("", "", "2026-10-29", "2026-11-27")]               // ?from=&to= như bỏ trống
    [InlineData(null, "2026-03-31", "2026-03-02", "2026-03-31")]   // chỉ to → lùi 29 ngày
    [InlineData("2026-11-01", null, "2026-11-01", "2026-11-27")]   // chỉ from → tới hôm nay
    [InlineData("2026-02-01", "2026-02-03", "2026-02-01", "2026-02-03")]
    public void Resolve_applies_defaults_from_shop_today(string? from, string? to, string expectedFrom, string expectedTo)
    {
        var range = new GetDailyOrderStatsQuery(from, to).Resolve(_shopToday);

        range.ShouldBe((DateOnly.Parse(expectedFrom, System.Globalization.CultureInfo.InvariantCulture),
            DateOnly.Parse(expectedTo, System.Globalization.CultureInfo.InvariantCulture)));
    }

    // ── Validator ───────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(null, null)]
    [InlineData("2026-11-27", "2026-11-27")]   // 1 ngày
    [InlineData("2026-01-01", "2026-03-31")]   // đúng 90 ngày (31 + 28 + 31)
    [InlineData(null, "2030-01-01")]           // tương lai vẫn hợp lệ (biểu đồ toàn 0)
    public void Valid_ranges_pass(string? from, string? to) =>
        new GetDailyOrderStatsQueryValidator(_clock).Validate(new GetDailyOrderStatsQuery(from, to)).IsValid.ShouldBeTrue();

    [Theory]
    [InlineData("2026-11-02", "2026-11-01", "From")]   // from > to
    [InlineData("2026-12-01", null, "From")]           // to mặc định = hôm nay (27/11) < from
    [InlineData("2026-01-01", "2026-04-01", "To")]     // 91 ngày
    [InlineData("26-11-01", null, "From")]             // sai định dạng
    [InlineData("2026/11/01", null, "From")]
    [InlineData("2026-02-30", null, "From")]           // ngày không tồn tại
    [InlineData(null, "abc", "To")]
    [InlineData(null, "0001-01-01", "To")]             // ngoài biên → tránh tràn DateOnly khi lùi 29 ngày
    [InlineData("9999-12-31", null, "From")]
    public void Invalid_ranges_fail_on_the_right_field(string? from, string? to, string field)
    {
        var result = new GetDailyOrderStatsQueryValidator(_clock).Validate(new GetDailyOrderStatsQuery(from, to));

        result.IsValid.ShouldBeFalse();
        result.Errors.Select(e => e.PropertyName).Distinct().ShouldBe([field]);
    }

    // ── Lấp ngày trống ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Fill_missing_days_returns_every_day_ascending_with_zeros_and_keeps_db_rows()
    {
        var from = new DateOnly(2026, 2, 27);
        var to = new DateOnly(2026, 3, 2); // qua cuối tháng 2 (năm không nhuận)
        var feb28 = new DailyOrderStatsItemDto(new DateOnly(2026, 2, 28), 3, 250_000m, 1, 1, 0, 1);
        var mar2 = new DailyOrderStatsItemDto(to, 1, 0m, 0, 0, 0, 1);
        var outside = new DailyOrderStatsItemDto(new DateOnly(2026, 3, 3), 9, 9m, 9, 0, 0, 0);

        var days = GetDailyOrderStatsQueryHandler.FillMissingDays(from, to, [mar2, outside, feb28]);

        days.ShouldBe(
        [
            DailyOrderStatsItemDto.Empty(new DateOnly(2026, 2, 27)),
            feb28,
            DailyOrderStatsItemDto.Empty(new DateOnly(2026, 3, 1)),
            mar2,
        ]);
    }

    [Fact]
    public void Fill_missing_days_with_no_rows_returns_all_zero_days()
    {
        var days = GetDailyOrderStatsQueryHandler.FillMissingDays(new DateOnly(2026, 1, 1), new DateOnly(2026, 3, 31), []);

        days.Count.ShouldBe(GetDailyOrderStatsQuery.MaxDays);
        days.ShouldAllBe(d => d.OrderCount == 0 && d.Revenue == 0m);
        days[^1].Date.ShouldBe(new DateOnly(2026, 3, 31));
    }

    // ── Handler ─────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Handler_queries_the_resolved_range_and_returns_filled_days_with_time_zone()
    {
        var day = new DailyOrderStatsItemDto(new DateOnly(2026, 11, 20), 2, 150_000m, 1, 0, 0, 1);
        var queries = new RecordingAdminOrderQueries([day]);

        var result = await new GetDailyOrderStatsQueryHandler(queries, _clock).Handle(new GetDailyOrderStatsQuery(), _ct);

        queries.Requested.ShouldBe((new DateOnly(2026, 10, 29), _shopToday));
        result.From.ShouldBe(new DateOnly(2026, 10, 29));
        result.To.ShouldBe(_shopToday);
        result.TimeZone.ShouldBe("Asia/Ho_Chi_Minh");
        result.Days.Count.ShouldBe(GetDailyOrderStatsQuery.DefaultDays);
        result.Days.Single(d => d.Date == day.Date).ShouldBe(day);
        result.Days.Where(d => d.Date != day.Date).ShouldAllBe(d => d.OrderCount == 0);
    }

    private sealed class RecordingAdminOrderQueries(IReadOnlyList<DailyOrderStatsItemDto> rows) : IAdminOrderQueries
    {
        public (DateOnly FirstDay, DateOnly LastDay)? Requested { get; private set; }

        public Task<IReadOnlyList<DailyOrderStatsItemDto>> GetDailyStatsAsync(
            DateOnly firstDay, DateOnly lastDay, CancellationToken cancellationToken)
        {
            Requested = (firstDay, lastDay);
            return Task.FromResult(rows);
        }

        public Task<PagedResult<AdminOrderSummaryDto>> ListOrdersAsync(
            Domain.Ordering.OrderStatus? status, int page, int pageSize, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AdminOrderDetailDto?> GetOrderAsync(Guid orderId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
