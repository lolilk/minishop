using System.Globalization;
using FluentValidation;
using Mediator;
using MiniShop.Application.Abstractions;
using MiniShop.Application.Common;

namespace MiniShop.Application.Features.Orders.Queries;

/// <summary>
/// N10 — Số đơn và doanh thu theo từng ngày (giờ shop) cho biểu đồ admin. <see cref="From"/>/<see cref="To"/> dạng
/// <c>yyyy-MM-dd</c>, tính cả hai đầu. Bỏ trống <see cref="To"/> = hôm nay; bỏ trống <see cref="From"/> =
/// <see cref="To"/> lùi <see cref="DefaultDays"/> − 1 ngày (tức 30 ngày gần nhất khi bỏ trống cả hai).
/// </summary>
/// <remarks>
/// Nhận chuỗi thay vì <see cref="DateOnly"/> để ngày sai định dạng cũng thành lỗi 400 theo field (<c>errors.from</c>)
/// qua FluentValidation, thay vì lỗi bind chung chung của Minimal API.
/// </remarks>
public sealed record GetDailyOrderStatsQuery(string? From = null, string? To = null) : IQuery<DailyOrderStatsDto>
{
    public const string DateFormat = "yyyy-MM-dd";
    public const int DefaultDays = 30;
    public const int MaxDays = 90;

    /// <summary>Biên ngày nhận vào — tránh tràn <see cref="DateOnly"/> khi cộng/trừ ngày (vd. 0001-01-01).</summary>
    public static readonly DateOnly MinDate = new(2000, 1, 1);

    public static readonly DateOnly MaxDate = new(9998, 12, 31);

    /// <summary>
    /// Khoảng ngày thật sự dùng sau khi áp mặc định; <c>null</c> nếu ngày sai định dạng. KHÔNG kiểm tra thứ tự hay độ
    /// dài — việc đó của validator.
    /// </summary>
    public (DateOnly From, DateOnly To)? Resolve(DateOnly today)
    {
        if (!TryParse(From, out var from) || !TryParse(To, out var to))
        {
            return null;
        }

        var end = to ?? today;
        return (from ?? end.AddDays(-(DefaultDays - 1)), end);
    }

    /// <summary>Số ngày trong khoảng, tính cả hai đầu.</summary>
    public static int DayCount(DateOnly from, DateOnly to) => to.DayNumber - from.DayNumber + 1;

    internal static bool TryParse(string? value, out DateOnly? date)
    {
        date = null;
        if (string.IsNullOrEmpty(value))
        {
            return true;
        }

        if (!DateOnly.TryParseExact(value, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            || parsed < MinDate
            || parsed > MaxDate)
        {
            return false;
        }

        date = parsed;
        return true;
    }
}

public sealed class GetDailyOrderStatsQueryValidator : AbstractValidator<GetDailyOrderStatsQuery>
{
    public GetDailyOrderStatsQueryValidator(TimeProvider clock)
    {
        RuleFor(x => x.From)
            .Must(value => GetDailyOrderStatsQuery.TryParse(value, out _))
            .WithMessage(FormatMessage("Ngày bắt đầu"));

        RuleFor(x => x.To)
            .Must(value => GetDailyOrderStatsQuery.TryParse(value, out _))
            .WithMessage(FormatMessage("Ngày kết thúc"));

        // Kiểm khoảng SAU khi áp mặc định (vd. chỉ gửi from ở tương lai → to = hôm nay < from).
        RuleFor(x => x).Custom((query, context) =>
        {
            if (query.Resolve(ShopTimeZone.Today(clock)) is not { } range)
            {
                return; // sai định dạng: đã báo ở rule theo field
            }

            var (from, to) = range;
            if (from > to)
            {
                context.AddFailure(nameof(query.From), "Ngày bắt đầu phải trước hoặc bằng ngày kết thúc.");
            }
            else if (GetDailyOrderStatsQuery.DayCount(from, to) > GetDailyOrderStatsQuery.MaxDays)
            {
                context.AddFailure(nameof(query.To), $"Khoảng thống kê tối đa {GetDailyOrderStatsQuery.MaxDays} ngày.");
            }
        });
    }

    private static string FormatMessage(string field) =>
        $"{field} phải có dạng {GetDailyOrderStatsQuery.DateFormat}, từ "
        + $"{GetDailyOrderStatsQuery.MinDate.ToString(GetDailyOrderStatsQuery.DateFormat, CultureInfo.InvariantCulture)} đến "
        + $"{GetDailyOrderStatsQuery.MaxDate.ToString(GetDailyOrderStatsQuery.DateFormat, CultureInfo.InvariantCulture)}.";
}

public sealed class GetDailyOrderStatsQueryHandler(IAdminOrderQueries orders, TimeProvider clock)
    : IQueryHandler<GetDailyOrderStatsQuery, DailyOrderStatsDto>
{
    public async ValueTask<DailyOrderStatsDto> Handle(GetDailyOrderStatsQuery query, CancellationToken cancellationToken)
    {
        // Validator đã chặn định dạng sai trước khi tới đây.
        var (from, to) = query.Resolve(ShopTimeZone.Today(clock))
            ?? throw new InvalidOperationException("Khoảng ngày chưa được kiểm tra.");

        var rows = await orders.GetDailyStatsAsync(from, to, cancellationToken);
        return new DailyOrderStatsDto(from, to, ShopTimeZone.Id, FillMissingDays(from, to, rows));
    }

    /// <summary>
    /// DB chỉ trả ngày CÓ đơn (GROUP BY); biểu đồ cần trục ngày liên tục nên lấp ngày trống bằng 0 ở đây. Dòng nằm ngoài
    /// khoảng bị bỏ qua.
    /// </summary>
    public static IReadOnlyList<DailyOrderStatsItemDto> FillMissingDays(
        DateOnly from, DateOnly to, IEnumerable<DailyOrderStatsItemDto> rows)
    {
        var byDate = rows.ToDictionary(row => row.Date);
        var days = new List<DailyOrderStatsItemDto>(Math.Max(0, GetDailyOrderStatsQuery.DayCount(from, to)));
        for (var date = from; date <= to; date = date.AddDays(1))
        {
            days.Add(byDate.GetValueOrDefault(date) ?? DailyOrderStatsItemDto.Empty(date));
        }

        return days;
    }
}
