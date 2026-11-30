import { Check, X } from 'lucide-react';
import { orderSteps, type StepState } from '@/features/orders/order-steps';
import type { OrderStatus } from '@/shared/api/generated/model';
import { useT } from '@/shared/i18n';
import { cn } from '@/shared/lib/utils';

const DOT: Record<StepState, string> = {
  done: 'border-green-600 bg-green-600 text-white dark:border-green-500 dark:bg-green-500 dark:text-green-950',
  current:
    'border-green-600 bg-background text-green-700 ring-4 ring-green-600/25 dark:border-green-500 dark:text-green-400 dark:ring-green-500/30',
  upcoming: 'border-muted-foreground/40 bg-muted text-muted-foreground',
  cancelled:
    'border-red-600 bg-red-600 text-white dark:border-red-500 dark:bg-red-500 dark:text-red-950',
};

const LABEL: Record<StepState, string> = {
  done: 'text-foreground',
  current: 'font-semibold text-foreground',
  upcoming: 'text-muted-foreground',
  cancelled: 'font-semibold text-red-700 dark:text-red-300',
};

/**
 * Thanh tiến trình đơn hàng: bước đã qua tick xanh, bước hiện tại có vòng sáng + chấm nhấp nháy, bước chưa tới màu
 * xám; đơn huỷ có bước "Đã huỷ" màu đỏ. Không chỉ dựa vào màu: mỗi bước có biểu tượng khác nhau và chữ ẩn cho trình
 * đọc màn hình ("Đã xong" / "Bước hiện tại" / "Chưa tới"), bước hiện tại có `aria-current="step"`.
 */
export function OrderStatusStepper({ status }: { status: OrderStatus }) {
  const { t } = useT();
  const steps = orderSteps(status);
  const lastIndex = steps.length - 1;

  return (
    <ol aria-label={t('orders.progress')} className="flex w-full items-start">
      {steps.map((step, i) => {
        const isCurrent =
          step.state === 'current' ||
          step.state === 'cancelled' ||
          (status === 'Completed' && i === lastIndex);
        // Đường nối tới bước sau: xanh khi bước sau đã qua/đang ở (đơn đã đi tới đó), đỏ khi bước sau là "Đã huỷ".
        const next = steps[i + 1];
        const connector =
          next?.state === 'cancelled'
            ? 'bg-red-600 dark:bg-red-500'
            : next && next.state !== 'upcoming'
              ? 'bg-green-600 dark:bg-green-500'
              : 'bg-muted-foreground/30';

        return (
          <li
            key={step.status}
            aria-current={isCurrent ? 'step' : undefined}
            data-state={step.state}
            className="relative flex flex-1 flex-col items-center gap-2 text-center"
          >
            {next && (
              <span
                aria-hidden="true"
                className={cn('absolute top-4 left-1/2 h-0.5 w-full', connector)}
              />
            )}
            <span
              aria-hidden="true"
              className={cn(
                'relative z-10 flex size-8 items-center justify-center rounded-full border-2',
                DOT[step.state],
              )}
            >
              {step.state === 'done' && <Check className="size-4" strokeWidth={3} />}
              {step.state === 'cancelled' && <X className="size-4" strokeWidth={3} />}
              {step.state === 'current' && (
                <span className="size-2.5 rounded-full bg-green-600 motion-safe:animate-pulse dark:bg-green-500" />
              )}
              {step.state === 'upcoming' && <span className="text-xs font-medium">{i + 1}</span>}
            </span>
            <span className={cn('px-1 text-xs sm:text-sm', LABEL[step.state])}>
              {t(`orderStatus.${step.status}`)}
              <span className="sr-only">
                {' — '}
                {t(`orders.step.${step.state}`)}
              </span>
            </span>
          </li>
        );
      })}
    </ol>
  );
}
