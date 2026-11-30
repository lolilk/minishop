import { render, screen, within } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { orderSteps } from '@/features/orders/order-steps';
import { OrderStatusStepper } from '@/features/orders/OrderStatusStepper';
import type { OrderStatus } from '@/shared/api/generated/model';

function steps(status: OrderStatus) {
  render(<OrderStatusStepper status={status} />);
  const list = screen.getByRole('list', { name: 'Tiến trình đơn hàng' });
  return within(list).getAllByRole('listitem');
}

describe('orderSteps', () => {
  it.each<[OrderStatus, string]>([
    ['New', 'New:current Confirmed:upcoming Completed:upcoming'],
    ['Confirmed', 'New:done Confirmed:current Completed:upcoming'],
    ['Completed', 'New:done Confirmed:done Completed:done'],
    ['Cancelled', 'New:done Cancelled:cancelled'],
  ])('%s → %s', (status, expected) => {
    expect(
      orderSteps(status)
        .map((s) => `${s.status}:${s.state}`)
        .join(' '),
    ).toBe(expected);
  });
});

describe('OrderStatusStepper', () => {
  it('đơn Mới: bước 1 là bước hiện tại, 2 bước sau chưa tới', () => {
    const [created, confirmed, completed] = steps('New');

    expect(created).toHaveAttribute('aria-current', 'step');
    expect(created).toHaveTextContent('Mới — bước hiện tại');
    expect(confirmed).not.toHaveAttribute('aria-current');
    expect(confirmed).toHaveTextContent('Đã xác nhận — chưa tới');
    expect(completed).toHaveTextContent('Hoàn thành — chưa tới');
  });

  it('đơn Đã xác nhận: bước trước tick xanh, bước giữa hiện tại', () => {
    const [created, confirmed, completed] = steps('Confirmed');

    expect(created).toHaveAttribute('data-state', 'done');
    expect(created).toHaveTextContent('Mới — đã xong');
    expect(confirmed).toHaveAttribute('aria-current', 'step');
    expect(confirmed).toHaveAttribute('data-state', 'current');
    expect(completed).toHaveAttribute('data-state', 'upcoming');
  });

  it('đơn Hoàn thành: mọi bước đã xong, bước cuối được đánh dấu hiện tại', () => {
    const items = steps('Completed');

    expect(items.map((li) => li.getAttribute('data-state'))).toEqual(['done', 'done', 'done']);
    expect(items[2]).toHaveAttribute('aria-current', 'step');
    expect(items.filter((li) => li.hasAttribute('aria-current'))).toHaveLength(1);
  });

  it('đơn Đã huỷ: chỉ có Mới (đã xong) → Đã huỷ (hiện tại), không hiện bước không bao giờ tới', () => {
    const items = steps('Cancelled');

    expect(items).toHaveLength(2);
    expect(items[0]).toHaveTextContent('Mới — đã xong');
    expect(items[1]).toHaveAttribute('aria-current', 'step');
    expect(items[1]).toHaveTextContent('Đã huỷ — đơn đã huỷ');
  });
});
