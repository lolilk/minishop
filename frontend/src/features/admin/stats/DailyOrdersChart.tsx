import { useEffect, useId, useRef, useState, type KeyboardEvent } from 'react';
import { axisScale, labelEvery, Y_INTERVALS } from '@/features/admin/stats/chart-scale';
import type { DailyOrderStatsItemDto } from '@/shared/api/generated/model';
import { useT } from '@/shared/i18n';
import {
  formatCalendarDate,
  formatCompactNumber,
  formatNumber,
  formatVnd,
} from '@/shared/lib/format';
import { cn } from '@/shared/lib/utils';

/** Bề rộng khi chưa đo được khung (lần vẽ đầu, jsdom không có ResizeObserver). */
const FALLBACK_WIDTH = 640;
/**
 * Mỗi ngày tối thiểu 7px: 30 ngày vừa khung ~317px của màn 375px; 90 ngày thì biểu đồ rộng hơn khung và cuộn
 * NGANG TRONG KHUNG (trang không tràn).
 */
const MIN_SLOT = 7;
const HEIGHT = 260;
const MARGIN = { top: 16, right: 56, bottom: 32, left: 40 } as const;
const TOOLTIP_WIDTH = 216;

/** Bề rộng khung chứa, cập nhật khi xoay màn/đổi cỡ cửa sổ (ResizeObserver gọi lần đầu ngay khi observe). */
function useContainerWidth() {
  const ref = useRef<HTMLDivElement>(null);
  const [width, setWidth] = useState(FALLBACK_WIDTH);
  useEffect(() => {
    const element = ref.current;
    if (!element || typeof ResizeObserver === 'undefined') return;
    const observer = new ResizeObserver(([entry]) => {
      const measured = Math.floor(entry?.contentRect.width ?? 0);
      if (measured > 0) setWidth(measured);
    });
    observer.observe(element);
    return () => {
      observer.disconnect();
    };
  }, []);
  return { ref, width };
}

interface DailyOrdersChartProps {
  days: readonly DailyOrderStatsItemDto[];
  className?: string;
}

/**
 * Biểu đồ cột (số đơn, trục trái) + đường (doanh thu, trục phải) theo ngày, vẽ bằng SVG thuần — không thêm
 * package chart. Màu từ token `--chart-1`/`--chart-2` (đổi theo chế độ Sáng/Tối, đạt ≥ 3:1 với nền).
 *
 * Bàn phím: mỗi ngày là một vùng focus được nhưng cả biểu đồ chỉ có MỘT điểm dừng Tab (roving tabindex);
 * mũi tên trái/phải (lên/xuống) chuyển ngày, Home/End về đầu/cuối. Ngày đang focus/hover hiện tooltip và nhãn
 * đọc màn hình đầy đủ. Bảng số liệu tương đương nằm ngoài component (trang thống kê).
 */
export function DailyOrdersChart({ days, className }: DailyOrdersChartProps) {
  const { t, locale } = useT();
  const titleId = useId();
  const descId = useId();
  const hintId = useId();
  const { ref, width: containerWidth } = useContainerWidth();
  const pointRefs = useRef<(SVGRectElement | null)[]>([]);
  const [tabIndexDay, setTabIndexDay] = useState(0);
  const [focusedDay, setFocusedDay] = useState<number | null>(null);
  const [hoveredDay, setHoveredDay] = useState<number | null>(null);

  const count = days.length;
  const width = Math.max(containerWidth, MARGIN.left + MARGIN.right + count * MIN_SLOT);
  const plotWidth = width - MARGIN.left - MARGIN.right;
  const plotHeight = HEIGHT - MARGIN.top - MARGIN.bottom;
  const slot = count > 0 ? plotWidth / count : plotWidth;
  const barWidth = Math.min(32, Math.max(2, slot * 0.6));

  const orderScale = axisScale(Math.max(0, ...days.map((d) => d.orderCount)), true);
  const revenueScale = axisScale(Math.max(0, ...days.map((d) => d.revenue)), false);
  const yOrders = (v: number) => MARGIN.top + plotHeight - (v / orderScale.max) * plotHeight;
  const yRevenue = (v: number) => MARGIN.top + plotHeight - (v / revenueScale.max) * plotHeight;
  const xCenter = (i: number) => MARGIN.left + slot * (i + 0.5);
  const every = labelEvery(count, plotWidth);

  const busiest = days.reduce<DailyOrderStatsItemDto | undefined>(
    (best, d) => (best === undefined || d.orderCount > best.orderCount ? d : best),
    undefined,
  );
  const linePoints = days
    .map((d, i) => `${xCenter(i).toFixed(1)},${yRevenue(d.revenue).toFixed(1)}`)
    .join(' ');

  const activeDay = focusedDay ?? hoveredDay;
  const active = activeDay === null ? undefined : days[activeDay];
  // Tab-stop luôn nằm trong khoảng (đổi từ 90 ngày về 7 ngày).
  const tabStop = Math.min(tabIndexDay, Math.max(0, count - 1));

  const moveFocus = (index: number) => {
    const next = Math.min(Math.max(index, 0), count - 1);
    setTabIndexDay(next);
    pointRefs.current[next]?.focus();
  };

  const onKeyDown = (event: KeyboardEvent<SVGRectElement>, index: number) => {
    const target: Partial<Record<string, number>> = {
      ArrowRight: index + 1,
      ArrowDown: index + 1,
      ArrowLeft: index - 1,
      ArrowUp: index - 1,
      Home: 0,
      End: count - 1,
    };
    const next = target[event.key];
    if (next === undefined) return;
    event.preventDefault();
    moveFocus(next);
  };

  const dayLabel = (d: DailyOrderStatsItemDto) =>
    t('admin.stats.chart.dayLabel', {
      date: formatCalendarDate(d.date, 'long', locale),
      count: d.orderCount,
      revenue: formatVnd(d.revenue, locale),
    });

  const tooltipLeft =
    activeDay === null
      ? 0
      : Math.min(Math.max(xCenter(activeDay) - TOOLTIP_WIDTH / 2, 0), width - TOOLTIP_WIDTH);

  return (
    <figure className={cn('flex min-w-0 flex-col gap-3', className)}>
      <figcaption className="flex flex-col gap-1">
        <span className="font-medium">{t('admin.stats.chart.title')}</span>
        <span id={hintId} className="text-xs text-muted-foreground">
          {t('admin.stats.chart.keyboardHint')}
        </span>
      </figcaption>

      {/* Cuộn ngang trong khung khi biểu đồ rộng hơn màn hình — trang không bao giờ tràn ngang. */}
      <div ref={ref} className="w-full overflow-x-auto overscroll-x-contain">
        <div className="relative" style={{ width }}>
          <svg
            role="group"
            aria-labelledby={titleId}
            aria-describedby={`${descId} ${hintId}`}
            width={width}
            height={HEIGHT}
            viewBox={`0 0 ${String(width)} ${String(HEIGHT)}`}
            className="block select-none"
          >
            <title id={titleId}>{t('admin.stats.chart.title')}</title>
            <desc id={descId}>
              {t('admin.stats.chart.desc', {
                max: busiest?.orderCount ?? 0,
                maxDate: busiest ? formatCalendarDate(busiest.date, 'long', locale) : '',
              })}
            </desc>

            {/* Lưới + trục: chỉ để nhìn — số liệu đọc được qua nhãn từng ngày và bảng số liệu. */}
            <g aria-hidden="true">
              {Array.from({ length: Y_INTERVALS + 1 }, (_, i) => {
                const y = MARGIN.top + plotHeight - (i / Y_INTERVALS) * plotHeight;
                return (
                  <g key={i}>
                    <line
                      x1={MARGIN.left}
                      x2={width - MARGIN.right}
                      y1={y}
                      y2={y}
                      className={i === 0 ? 'stroke-muted-foreground' : 'stroke-border'}
                      strokeWidth={1}
                    />
                    <text
                      x={MARGIN.left - 6}
                      y={y}
                      dy="0.32em"
                      textAnchor="end"
                      className="fill-muted-foreground text-[11px] tabular-nums"
                    >
                      {formatNumber(orderScale.ticks[i] ?? 0, locale)}
                    </text>
                    <text
                      x={width - MARGIN.right + 6}
                      y={y}
                      dy="0.32em"
                      textAnchor="start"
                      className="fill-muted-foreground text-[11px] tabular-nums"
                    >
                      {formatCompactNumber(revenueScale.ticks[i] ?? 0, locale)}
                    </text>
                  </g>
                );
              })}
              <text
                x={width - MARGIN.right + 6}
                y={MARGIN.top - 6}
                textAnchor="start"
                className="fill-muted-foreground text-[11px]"
              >
                ₫
              </text>
              {days.map((d, i) =>
                i % every === 0 ? (
                  <text
                    key={d.date}
                    x={xCenter(i)}
                    y={HEIGHT - MARGIN.bottom + 18}
                    textAnchor="middle"
                    className="fill-muted-foreground text-[11px] tabular-nums"
                  >
                    {formatCalendarDate(d.date, 'short', locale)}
                  </text>
                ) : null,
              )}
            </g>

            {/* Nền làm nổi ngày đang xem. */}
            {activeDay !== null && (
              <rect
                aria-hidden="true"
                x={MARGIN.left + slot * activeDay}
                y={MARGIN.top}
                width={slot}
                height={plotHeight}
                className="fill-muted"
              />
            )}

            <g aria-hidden="true">
              {days.map((d, i) => {
                const y = yOrders(d.orderCount);
                return (
                  <rect
                    key={d.date}
                    x={xCenter(i) - barWidth / 2}
                    y={y}
                    width={barWidth}
                    height={MARGIN.top + plotHeight - y}
                    rx={Math.min(3, barWidth / 4)}
                    className="fill-chart-1"
                  />
                );
              })}
            </g>

            {/* Đường doanh thu: viền màu nền phía dưới tách đường khỏi cột (hai màu không chỉ khác nhau ở độ sáng). */}
            <g aria-hidden="true" fill="none" strokeLinejoin="round" strokeLinecap="round">
              <polyline points={linePoints} className="stroke-background" strokeWidth={5} />
              <polyline points={linePoints} className="stroke-chart-2" strokeWidth={2.5} />
              {days.map((d, i) => (
                <circle
                  key={d.date}
                  cx={xCenter(i)}
                  cy={yRevenue(d.revenue)}
                  r={activeDay === i ? 4.5 : 2.5}
                  className="fill-chart-2 stroke-background"
                  strokeWidth={1.5}
                />
              ))}
            </g>

            {/* Vùng tương tác từng ngày: cao bằng cả vùng vẽ (dễ trỏ chuột), một điểm dừng Tab cho cả biểu đồ. */}
            <g role="list">
              {days.map((d, i) => (
                <rect
                  key={d.date}
                  ref={(el) => {
                    pointRefs.current[i] = el;
                  }}
                  role="listitem"
                  aria-label={dayLabel(d)}
                  tabIndex={i === tabStop ? 0 : -1}
                  x={MARGIN.left + slot * i}
                  y={MARGIN.top}
                  width={slot}
                  height={plotHeight}
                  fill="transparent"
                  className={cn(
                    'outline-none',
                    focusedDay === i && 'stroke-foreground [stroke-width:2px]',
                  )}
                  onFocus={() => {
                    setTabIndexDay(i);
                    setFocusedDay(i);
                  }}
                  onBlur={() => {
                    setFocusedDay(null);
                  }}
                  onPointerEnter={() => {
                    setHoveredDay(i);
                  }}
                  onPointerLeave={() => {
                    setHoveredDay(null);
                  }}
                  onKeyDown={(event) => {
                    onKeyDown(event, i);
                  }}
                />
              ))}
            </g>
          </svg>

          {active && activeDay !== null && (
            // Chỉ để nhìn: trình đọc màn hình đã nghe đủ nội dung qua aria-label của ngày đang focus.
            <div
              aria-hidden="true"
              data-testid="chart-tooltip"
              className="pointer-events-none absolute top-1 z-10 flex flex-col gap-0.5 rounded-lg border bg-popover p-2 text-xs text-popover-foreground shadow-md"
              style={{ left: tooltipLeft, width: TOOLTIP_WIDTH }}
            >
              <span className="font-medium">{formatCalendarDate(active.date, 'long', locale)}</span>
              <span className="flex items-center justify-between gap-2">
                <span className="flex items-center gap-1.5">
                  <span className="size-2.5 rounded-sm bg-chart-1" />
                  {t('admin.stats.col.orders')}
                </span>
                <span className="tabular-nums">{formatNumber(active.orderCount, locale)}</span>
              </span>
              <span className="flex items-center justify-between gap-2">
                <span className="flex items-center gap-1.5">
                  <span className="h-0.5 w-2.5 rounded-full bg-chart-2" />
                  {t('admin.stats.col.revenue')}
                </span>
                <span className="tabular-nums">{formatVnd(active.revenue, locale)}</span>
              </span>
              <span className="text-muted-foreground">
                {t('orderStatus.New')} {active.newCount} · {t('orderStatus.Confirmed')}{' '}
                {active.confirmedCount} · {t('orderStatus.Completed')} {active.completedCount} ·{' '}
                {t('orderStatus.Cancelled')} {active.cancelledCount}
              </span>
            </div>
          )}
        </div>
      </div>

      <ul
        aria-label={t('admin.stats.chart.legend')}
        className="flex flex-wrap gap-x-4 gap-y-1 text-xs text-muted-foreground"
      >
        <li className="flex items-center gap-1.5">
          <span aria-hidden="true" className="size-3 rounded-sm bg-chart-1" />
          {t('admin.stats.chart.legendOrders')}
        </li>
        <li className="flex items-center gap-1.5">
          <svg aria-hidden="true" width={16} height={12} viewBox="0 0 16 12">
            <line x1={0} x2={16} y1={6} y2={6} className="stroke-chart-2" strokeWidth={2.5} />
            <circle cx={8} cy={6} r={3} className="fill-chart-2" />
          </svg>
          {t('admin.stats.chart.legendRevenue')}
        </li>
      </ul>
    </figure>
  );
}
