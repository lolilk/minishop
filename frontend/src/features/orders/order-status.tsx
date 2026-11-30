import { useT } from '@/shared/i18n';
import type { OrderStatus } from '@/shared/api/generated/model';
import { cn } from '@/shared/lib/utils';

const STYLE: Record<OrderStatus, string> = {
  // dark: nền đậm + chữ sáng cùng tông (N10) — contrast kiểm ở app/theme-contrast.test.ts.
  New: 'border-blue-300 bg-blue-50 text-blue-900 dark:border-blue-800 dark:bg-blue-950 dark:text-blue-100',
  Confirmed:
    'border-amber-300 bg-amber-50 text-amber-900 dark:border-amber-800 dark:bg-amber-950 dark:text-amber-100',
  Completed:
    'border-green-300 bg-green-50 text-green-900 dark:border-green-800 dark:bg-green-950 dark:text-green-100',
  Cancelled:
    'border-gray-300 bg-gray-100 text-gray-800 dark:border-gray-700 dark:bg-gray-800 dark:text-gray-100',
};

/** Badge trạng thái đơn: có chữ theo ngôn ngữ (không chỉ dựa vào màu), màu chữ đậm đủ contrast. */
export function OrderStatusBadge({ status }: { status: OrderStatus }) {
  const { t } = useT();
  return (
    <span
      data-slot="order-status-badge"
      className={cn(
        'inline-flex items-center rounded-full border px-2.5 py-0.5 text-xs font-medium',
        STYLE[status],
      )}
    >
      {t(`orderStatus.${status}`)}
    </span>
  );
}
