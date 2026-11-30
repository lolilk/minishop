import { ORDER_STATUSES } from '@/features/admin/orders/order-filter';
import type { DailyOrderStatsItemDto, OrderStatus } from '@/shared/api/generated/model';
import {
  Table,
  TableBody,
  TableCell,
  TableFooter,
  TableHead,
  TableHeader,
  TableRow,
} from '@/shared/components/ui/table';
import { useT } from '@/shared/i18n';
import { formatCalendarDate, formatNumber, formatVnd } from '@/shared/lib/format';

type NumericKey = Exclude<keyof DailyOrderStatsItemDto, 'date'>;

const STATUS_COUNT: Readonly<Record<OrderStatus, NumericKey>> = {
  New: 'newCount',
  Confirmed: 'confirmedCount',
  Completed: 'completedCount',
  Cancelled: 'cancelledCount',
};

function sumOf(days: readonly DailyOrderStatsItemDto[], key: NumericKey): number {
  return days.reduce((total, d) => total + d[key], 0);
}

interface StatsDataTableProps {
  days: readonly DailyOrderStatsItemDto[];
}

/**
 * Bảng số liệu tương đương biểu đồ (WCAG 1.1.1): người không xem được biểu đồ đọc đủ từng ngày. Thu gọn trong
 * `<details>` để trang gọn; mở bằng Enter/Space trên `<summary>`. Ngày là tiêu đề hàng (`th scope="row"`) nên trình
 * đọc màn hình đọc "26/11/2026, Số đơn, 3".
 */
export function StatsDataTable({ days }: StatsDataTableProps) {
  const { t, locale } = useT();
  return (
    <details className="rounded-xl border">
      <summary className="cursor-pointer rounded-xl px-4 py-3 text-sm font-medium outline-none hover:bg-muted focus-visible:ring-3 focus-visible:ring-ring/50">
        {t('admin.stats.table.summary')}
      </summary>
      <div className="border-t px-2 pb-2">
        <Table aria-label={t('admin.stats.table.label')}>
          <TableHeader>
            <TableRow>
              <TableHead scope="col">{t('admin.stats.col.date')}</TableHead>
              <TableHead scope="col" className="text-right">
                {t('admin.stats.col.orders')}
              </TableHead>
              {ORDER_STATUSES.map((status) => (
                <TableHead key={status} scope="col" className="text-right">
                  {t(`orderStatus.${status}`)}
                </TableHead>
              ))}
              <TableHead scope="col" className="text-right">
                {t('admin.stats.col.revenue')}
              </TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {days.map((d) => (
              <TableRow key={d.date}>
                <TableHead scope="row" className="font-normal tabular-nums">
                  <time dateTime={d.date}>{formatCalendarDate(d.date, 'medium', locale)}</time>
                </TableHead>
                <TableCell className="text-right tabular-nums">
                  {formatNumber(d.orderCount, locale)}
                </TableCell>
                {ORDER_STATUSES.map((status) => (
                  <TableCell key={status} className="text-right tabular-nums">
                    {formatNumber(d[STATUS_COUNT[status]], locale)}
                  </TableCell>
                ))}
                <TableCell className="text-right tabular-nums">
                  {formatVnd(d.revenue, locale)}
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
          <TableFooter>
            <TableRow>
              <TableHead scope="row">{t('admin.stats.table.total')}</TableHead>
              <TableCell className="text-right tabular-nums">
                {formatNumber(sumOf(days, 'orderCount'), locale)}
              </TableCell>
              {ORDER_STATUSES.map((status) => (
                <TableCell key={status} className="text-right tabular-nums">
                  {formatNumber(sumOf(days, STATUS_COUNT[status]), locale)}
                </TableCell>
              ))}
              <TableCell className="text-right tabular-nums">
                {formatVnd(sumOf(days, 'revenue'), locale)}
              </TableCell>
            </TableRow>
          </TableFooter>
        </Table>
      </div>
    </details>
  );
}
