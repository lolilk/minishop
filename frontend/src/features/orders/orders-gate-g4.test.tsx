/**
 * Cổng G4 (tester) — bổ sung biên cho màn Đặt hàng và Chi tiết đơn mà CheckoutPage.test / MyOrders.test chưa có:
 * nút "Huỷ đơn" vắng mặt ở MỌI trạng thái đóng, huỷ trả 409 do xung đột song song, huỷ trả 404, và lỗi 400/503
 * của checkout đổ đúng chỗ (nhiều ô + focus ô đầu, giỏ trống → về giỏ, Redis lỗi → báo ở đầu form).
 */
import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse, type HttpHandler } from 'msw';
import { toast } from 'sonner';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { routes } from '@/app/routes';
import type { MyOrderDetailDto } from '@/shared/api/generated/model';
import { useAuthStore } from '@/shared/auth';
import { fakeSession, resetAuthStore } from '@/test/auth';
import { cartApi, cartLine } from '@/test/msw/cart';
import { makeProducts } from '@/test/msw/catalog';
import { server } from '@/test/msw/server';
import { renderRoutes } from '@/test/render';

const ORDERS_URL = '/api/v1/orders';
const MINE_URL = '/api/v1/orders/mine';
const ORDER_ID = '0193a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b';
const PROBLEM_HEADERS = { 'Content-Type': 'application/problem+json' };
const [P1] = makeProducts() as [ReturnType<typeof makeProducts>[number]];

function detail(overrides: Partial<MyOrderDetailDto> = {}): MyOrderDetailDto {
  return {
    id: ORDER_ID,
    status: 'New',
    total: 500000,
    createdAt: '2026-11-15T05:30:00Z',
    updatedAt: null,
    shipping: { recipientName: 'Nguyễn Văn A', phone: '0901234567', address: '12 Lê Lợi, Q1' },
    items: [
      {
        productId: 'p1',
        productName: 'Áo thun',
        unitPrice: 250000,
        quantity: 2,
        lineTotal: 500000,
      },
    ],
    canCancel: true,
    ...overrides,
  };
}

function setup(path: string, handlers: HttpHandler[], cartItems = [cartLine(P1, 1)]) {
  server.use(...cartApi(cartItems).handlers, ...handlers);
  const user = userEvent.setup();
  return { ...renderRoutes(routes, path, { toaster: true }), user };
}

async function fillCheckout(user: ReturnType<typeof userEvent.setup>) {
  await user.type(await screen.findByLabelText('Họ tên người nhận'), 'Nguyễn Văn A');
  await user.type(screen.getByLabelText('Số điện thoại'), '0901234567');
  await user.type(screen.getByLabelText('Địa chỉ giao hàng'), '12 Lê Lợi, Quận 1, TP.HCM');
}

async function confirmCancel(user: ReturnType<typeof userEvent.setup>) {
  await user.click(await screen.findByRole('button', { name: 'Huỷ đơn' }));
  await user.click(
    within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Xác nhận huỷ' }),
  );
}

beforeEach(() => {
  resetAuthStore();
  useAuthStore.getState().setSession(fakeSession('token-customer'));
});

afterEach(() => {
  resetAuthStore();
  toast.dismiss();
});

describe('Cổng G4 — Chi tiết đơn: nút Huỷ chỉ khi New (F13, R2)', () => {
  it.each([
    ['Confirmed', 'Đã xác nhận'],
    ['Completed', 'Hoàn thành'],
    ['Cancelled', 'Đã huỷ'],
  ] as const)('đơn %s (badge "%s") không có nút Huỷ đơn', async (status, label) => {
    setup(`/orders/${ORDER_ID}`, [
      http.get(`${MINE_URL}/${ORDER_ID}`, () =>
        HttpResponse.json(detail({ status, canCancel: false })),
      ),
    ]);
    expect(
      await screen.findByText(label, { selector: '[data-slot="order-status-badge"]' }),
    ).toBeInTheDocument();
    expect(screen.getByRole('table')).toHaveTextContent('Áo thun');
    expect(screen.queryByRole('button', { name: 'Huỷ đơn' })).not.toBeInTheDocument();
  });

  it('409 xung đột song song (code concurrency) → toast + refetch, nút biến mất', async () => {
    let getCalls = 0;
    const { user } = setup(`/orders/${ORDER_ID}`, [
      http.get(`${MINE_URL}/${ORDER_ID}`, () => {
        getCalls += 1;
        return HttpResponse.json(
          getCalls === 1 ? detail() : detail({ status: 'Confirmed', canCancel: false }),
        );
      }),
      http.post(`${MINE_URL}/${ORDER_ID}/cancel`, () =>
        HttpResponse.json(
          { status: 409, title: 'Dữ liệu đã bị thay đổi', code: 'concurrency' },
          { status: 409, headers: PROBLEM_HEADERS },
        ),
      ),
    ]);
    await confirmCancel(user);
    expect(
      await screen.findByText(
        'Đơn hàng đã được cập nhật nên không thể huỷ. Thông tin đơn đã được tải lại.',
      ),
    ).toBeInTheDocument();
    expect(
      await screen.findByText('Đã xác nhận', { selector: '[data-slot="order-status-badge"]' }),
    ).toBeInTheDocument();
    expect(getCalls).toBeGreaterThanOrEqual(2);
    expect(screen.queryByRole('button', { name: 'Huỷ đơn' })).not.toBeInTheDocument();
  });

  it('huỷ trả 404 (đơn không còn thuộc tài khoản) → toast lỗi, refetch hiện "Không tìm thấy"', async () => {
    let gone = false;
    const { user } = setup(`/orders/${ORDER_ID}`, [
      http.get(`${MINE_URL}/${ORDER_ID}`, () =>
        gone
          ? HttpResponse.json(
              { status: 404, title: 'Không tìm thấy' },
              { status: 404, headers: PROBLEM_HEADERS },
            )
          : HttpResponse.json(detail()),
      ),
      http.post(`${MINE_URL}/${ORDER_ID}/cancel`, () => {
        gone = true;
        return HttpResponse.json(
          { status: 404, title: 'Không tìm thấy' },
          { status: 404, headers: PROBLEM_HEADERS },
        );
      }),
    ]);
    await confirmCancel(user);
    expect(
      await screen.findByText('Không huỷ được đơn hàng, vui lòng thử lại.'),
    ).toBeInTheDocument();
    expect(await screen.findByText('Không tìm thấy đơn hàng.')).toBeInTheDocument();
  });
});

describe('Cổng G4 — Đặt hàng: lỗi server hiện đúng chỗ (F10)', () => {
  it('400 errors.name + errors.address → cả hai ô báo lỗi, focus ô đầu tiên (Họ tên)', async () => {
    const { user, router } = setup('/checkout', [
      http.post(ORDERS_URL, () =>
        HttpResponse.json(
          {
            status: 400,
            title: 'Dữ liệu không hợp lệ',
            errors: { address: ['Địa chỉ quá ngắn.'], name: ['Họ tên quá dài.'] },
          },
          { status: 400, headers: PROBLEM_HEADERS },
        ),
      ),
    ]);
    await fillCheckout(user);
    await user.click(screen.getByRole('button', { name: 'Xác nhận đặt hàng' }));

    expect(await screen.findByText('Họ tên quá dài.')).toBeInTheDocument();
    expect(screen.getByText('Địa chỉ quá ngắn.')).toBeInTheDocument();
    expect(screen.getByLabelText('Họ tên người nhận')).toHaveAttribute('aria-invalid', 'true');
    expect(screen.getByLabelText('Địa chỉ giao hàng')).toHaveAttribute('aria-invalid', 'true');
    expect(screen.getByLabelText('Số điện thoại')).not.toHaveAttribute('aria-invalid', 'true');
    expect(screen.getByLabelText('Họ tên người nhận')).toHaveFocus();
    expect(router.state.location.pathname).toBe('/checkout');
  });

  it('400 order.empty_cart (không có errors) → toast "giỏ trống" và quay về giỏ', async () => {
    const { user, router } = setup('/checkout', [
      http.post(ORDERS_URL, () =>
        HttpResponse.json(
          { status: 400, title: 'Giỏ hàng trống', code: 'order.empty_cart' },
          { status: 400, headers: PROBLEM_HEADERS },
        ),
      ),
    ]);
    await fillCheckout(user);
    await user.click(screen.getByRole('button', { name: 'Xác nhận đặt hàng' }));

    await waitFor(() => {
      expect(router.state.location.pathname).toBe('/cart');
    });
    expect(await screen.findByText('Giỏ hàng đang trống, không thể đặt hàng.')).toBeInTheDocument();
  });

  it('503 cart.unavailable → báo ở đầu form, ở lại trang, giữ dữ liệu đã nhập', async () => {
    const { user, router } = setup('/checkout', [
      http.post(ORDERS_URL, () =>
        HttpResponse.json(
          { status: 503, title: 'Tạm thời không khả dụng', code: 'cart.unavailable' },
          { status: 503, headers: PROBLEM_HEADERS },
        ),
      ),
    ]);
    await fillCheckout(user);
    await user.click(screen.getByRole('button', { name: 'Xác nhận đặt hàng' }));

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Giỏ hàng tạm thời không khả dụng, vui lòng thử lại sau.',
    );
    expect(router.state.location.pathname).toBe('/checkout');
    expect(screen.getByLabelText('Họ tên người nhận')).toHaveValue('Nguyễn Văn A');
    expect(screen.getByRole('button', { name: 'Xác nhận đặt hàng' })).toBeEnabled();
  });
});
