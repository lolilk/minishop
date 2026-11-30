import type { OrderStatus } from '@/shared/api/generated/model';

export type StepState = 'done' | 'current' | 'upcoming' | 'cancelled';

export interface OrderStep {
  status: OrderStatus;
  state: StepState;
}

/** Luồng chính New → Confirmed → Completed (state machine của `Order`). */
const FLOW: readonly OrderStatus[] = ['New', 'Confirmed', 'Completed'];

/**
 * Trạng thái từng bước theo trạng thái hiện tại của đơn:
 * - bước trước bước hiện tại: `done`; bước hiện tại: `current`; sau đó: `upcoming`.
 * - `Completed` là điểm cuối: mọi bước `done` (bước cuối vẫn là bước hiện tại để đánh dấu `aria-current`).
 * - `Cancelled` chỉ đi từ `New`: hiển thị `New` đã qua rồi bước "Đã huỷ" (không hiện các bước không bao giờ tới).
 */
export function orderSteps(status: OrderStatus): OrderStep[] {
  if (status === 'Cancelled') {
    return [
      { status: 'New', state: 'done' },
      { status: 'Cancelled', state: 'cancelled' },
    ];
  }
  const index = FLOW.indexOf(status);
  return FLOW.map((step, i) => ({
    status: step,
    state: i < index || status === 'Completed' ? 'done' : i === index ? 'current' : 'upcoming',
  }));
}
