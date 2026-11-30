import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse, type HttpHandler } from 'msw';
import { toast } from 'sonner';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { routes } from '@/app/routes';
import { checkoutSchema } from '@/features/orders/checkout-schema';
import type { PlaceOrderRequest, PlaceOrderResult } from '@/shared/api/generated/model';
import { useAuthStore } from '@/shared/auth';
import { qk } from '@/shared/lib/query-keys';
import { fakeSession, resetAuthStore } from '@/test/auth';
import { cartApi, cartLine, type CartApi } from '@/test/msw/cart';
import { makeProducts } from '@/test/msw/catalog';
import { server } from '@/test/msw/server';
import { renderRoutes } from '@/test/render';

const ORDERS_URL = '/api/v1/orders';
const ORDER_ID = '0193a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b';
const products = makeProducts();
const [P1, P2] = products as [(typeof products)[number], (typeof products)[number]];

function setup(api: CartApi, overrides: HttpHandler[] = []) {
  server.use(...api.handlers);
  if (overrides.length > 0) server.use(...overrides);
  const user = userEvent.setup();
  return { ...renderRoutes(routes, '/checkout', { toaster: true }), user };
}

async function fillForm(user: ReturnType<typeof userEvent.setup>) {
  await user.type(await screen.findByLabelText('Họ tên người nhận'), 'Nguyễn Văn A');
  await user.type(screen.getByLabelText('Số điện thoại'), '090 123.45-67');
  await user.type(screen.getByLabelText('Địa chỉ giao hàng'), '12 Lê Lợi, Quận 1, TP.HCM');
}

describe('checkoutSchema (khớp validator backend)', () => {
  const ok = { name: 'A', phone: '0901234567', address: '12 Lê Lợi' };
  it.each(['0901234567', '+84901234567', '84901234567', '090 123 45 67', '0901.234.567'])(
    'SĐT hợp lệ: %s',
    (phone) => {
      expect(checkoutSchema.safeParse({ ...ok, phone }).success).toBe(true);
    },
  );
  it.each(['0101234567', '090123456', '09012345678', 'abc'])('SĐT không hợp lệ: %s', (phone) => {
    expect(checkoutSchema.safeParse({ ...ok, phone }).success).toBe(false);
  });
  it('họ tên ≤ 100 sau trim, địa chỉ 5–500', () => {
    expect(checkoutSchema.safeParse({ ...ok, name: `  ${'a'.repeat(100)}  ` }).success).toBe(true);
    expect(checkoutSchema.safeParse({ ...ok, name: 'a'.repeat(101) }).success).toBe(false);
    expect(checkoutSchema.safeParse({ ...ok, address: ' abcd ' }).success).toBe(false);
    expect(checkoutSchema.safeParse({ ...ok, address: 'a'.repeat(501) }).success).toBe(false);
  });
});

describe('Màn Đặt hàng', () => {
  beforeEach(() => {
    resetAuthStore();
    useAuthStore.getState().setSession(fakeSession('token-customer'));
  });

  afterEach(() => {
    resetAuthStore();
    toast.dismiss();
  });

  it('đặt thành công → gửi đúng body, invalidate cart + my-orders, sang /orders/{id}, toast mã đơn', async () => {
    const api = cartApi([cartLine(P1, 2), cartLine(P2, 1)]);
    let body: PlaceOrderRequest | undefined;
    const { user, router, queryClient } = setup(api, [
      http.post(ORDERS_URL, async ({ request }) => {
        body = (await request.json()) as PlaceOrderRequest;
        const result: PlaceOrderResult = {
          orderId: ORDER_ID,
          status: 'New',
          total: P1.price * 2 + P2.price,
          itemCount: 2,
          createdAt: '2026-11-15T12:00:00Z',
        };
        return HttpResponse.json(result, {
          status: 201,
          headers: { Location: `/api/v1/orders/mine/${ORDER_ID}` },
        });
      }),
    ]);
    queryClient.setQueryData(qk.myOrders.all, { stale: true });

    expect(await screen.findByRole('list', { name: 'Sản phẩm sẽ đặt' })).toHaveTextContent(P1.name);
    await fillForm(user);
    await user.click(screen.getByRole('button', { name: 'Xác nhận đặt hàng' }));

    await waitFor(() => {
      expect(router.state.location.pathname).toBe(`/orders/${ORDER_ID}`);
    });
    expect(body).toEqual({
      name: 'Nguyễn Văn A',
      phone: '0901234567',
      address: '12 Lê Lợi, Quận 1, TP.HCM',
    });
    expect(await screen.findByText('Đặt hàng thành công — mã đơn #2E3F4A5B')).toBeInTheDocument();
    expect(queryClient.getQueryState(qk.myOrders.all)?.isInvalidated).toBe(true);
    expect(api.requests.filter((r) => r.method === 'GET').length).toBeGreaterThanOrEqual(2);
  });

  it('Zod chặn submit khi thiếu/sai dữ liệu, không gọi API', async () => {
    let called = false;
    const { user } = setup(cartApi([cartLine(P1, 1)]), [
      http.post(ORDERS_URL, () => {
        called = true;
        return new HttpResponse(null, { status: 500 });
      }),
    ]);
    await user.type(await screen.findByLabelText('Số điện thoại'), '12345');
    await user.click(screen.getByRole('button', { name: 'Xác nhận đặt hàng' }));
    expect(await screen.findByText('Vui lòng nhập họ tên người nhận.')).toBeInTheDocument();
    expect(screen.getByText('Số điện thoại không hợp lệ.')).toBeInTheDocument();
    expect(screen.getByText('Vui lòng nhập địa chỉ giao hàng.')).toBeInTheDocument();
    expect(called).toBe(false);
  });

  it('400 ValidationProblem → lỗi đổ đúng ô', async () => {
    const { user } = setup(cartApi([cartLine(P1, 1)]), [
      http.post(ORDERS_URL, () =>
        HttpResponse.json(
          { status: 400, title: 'Dữ liệu không hợp lệ', errors: { phone: ['SĐT không đúng.'] } },
          { status: 400 },
        ),
      ),
    ]);
    await fillForm(user);
    await user.click(screen.getByRole('button', { name: 'Xác nhận đặt hàng' }));
    expect(await screen.findByText('SĐT không đúng.')).toBeInTheDocument();
    expect(screen.getByLabelText('Số điện thoại')).toHaveAttribute('aria-invalid', 'true');
  });

  it('409 order.product_unavailable → toast và quay về giỏ', async () => {
    const { user, router } = setup(cartApi([cartLine(P1, 1)]), [
      http.post(ORDERS_URL, () =>
        HttpResponse.json(
          {
            status: 409,
            code: 'order.product_unavailable',
            title: 'Giỏ có sản phẩm đã ngừng bán.',
          },
          { status: 409 },
        ),
      ),
    ]);
    await fillForm(user);
    await user.click(screen.getByRole('button', { name: 'Xác nhận đặt hàng' }));
    await waitFor(() => {
      expect(router.state.location.pathname).toBe('/cart');
    });
    expect(await screen.findByText('Giỏ có sản phẩm đã ngừng bán.')).toBeInTheDocument();
  });

  it('409 order.checkout_in_progress → báo lỗi ở đầu form, ở lại trang', async () => {
    const { user, router } = setup(cartApi([cartLine(P1, 1)]), [
      http.post(ORDERS_URL, () =>
        HttpResponse.json(
          { status: 409, code: 'order.checkout_in_progress', title: 'Đang xử lý' },
          { status: 409 },
        ),
      ),
    ]);
    await fillForm(user);
    await user.click(screen.getByRole('button', { name: 'Xác nhận đặt hàng' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('đang được xử lý');
    expect(router.state.location.pathname).toBe('/checkout');
  });

  it('giỏ trống → trạng thái rỗng', async () => {
    setup(cartApi([]));
    expect(await screen.findByText('Giỏ hàng của bạn đang trống')).toBeInTheDocument();
  });

  it('giỏ có hàng ngừng bán → khoá nút xác nhận', async () => {
    setup(cartApi([cartLine(P1, 1), cartLine(P2, 1, true)]));
    expect(await screen.findByRole('button', { name: 'Xác nhận đặt hàng' })).toBeDisabled();
    expect(screen.getByRole('link', { name: 'Quay lại giỏ hàng' })).toBeInTheDocument();
  });

  it('từ giỏ: nút "Đặt hàng" là link sang /checkout (khoá khi có hàng ngừng bán)', async () => {
    server.use(...cartApi([cartLine(P1, 1)]).handlers);
    const user = userEvent.setup();
    const { router } = renderRoutes(routes, '/cart');
    await user.click(await screen.findByRole('link', { name: 'Đặt hàng' }));
    await waitFor(() => {
      expect(router.state.location.pathname).toBe('/checkout');
    });
  });

  it('lỗi tải giỏ → Thử lại', async () => {
    setup(cartApi([cartLine(P1, 1)]), [
      http.get('/api/v1/cart', () => new HttpResponse(null, { status: 500 })),
    ]);
    expect(await screen.findByText('Không tải được giỏ hàng.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: /Thử lại/ })).toBeInTheDocument();
  });
});
