import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { delay, http, HttpResponse, type HttpHandler } from 'msw';
import { toast } from 'sonner';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { routes } from '@/app/routes';
import { useAuthStore } from '@/shared/auth';
import { fakeAdminSession, fakeSession, resetAuthStore } from '@/test/auth';
import { CART_ITEM_URL, CART_URL, cartApi, cartLine, type CartApi } from '@/test/msw/cart';
import { makeProducts } from '@/test/msw/catalog';
import { server } from '@/test/msw/server';
import { renderRoutes } from '@/test/render';

const products = makeProducts();
const [P1, P2, P3] = products as [
  (typeof products)[number],
  (typeof products)[number],
  (typeof products)[number],
];

/** Chuẩn hoá khoảng trắng (Intl chèn NBSP trước ₫). */
const nbsp = (s: string) => s.replace(/\s/gu, ' ');

function setup(api: CartApi, overrides: HttpHandler[] = []) {
  server.use(...api.handlers);
  // Đăng ký sau → được ưu tiên hơn handler mặc định.
  if (overrides.length > 0) server.use(...overrides);
  const user = userEvent.setup();
  return { ...renderRoutes(routes, '/cart', { toaster: true }), user };
}

function header() {
  return within(screen.getByRole('navigation', { name: 'Điều hướng chính' }));
}

function line(name: string) {
  const list = screen.getByRole('list', { name: 'Sản phẩm trong giỏ' });
  const item = within(list)
    .getAllByRole('listitem')
    .find((li) => within(li).queryByRole('heading', { name }));
  if (!item) throw new Error(`Không thấy dòng ${name}`);
  return within(item);
}

describe('Màn Giỏ hàng', () => {
  beforeEach(() => {
    resetAuthStore();
    useAuthStore.getState().setSession(fakeSession('token-customer'));
  });

  afterEach(() => {
    resetAuthStore();
    // Store toast của sonner là singleton của module: không để toast của test này lọt sang test sau.
    toast.dismiss();
  });

  it('skeleton → các dòng, đơn giá, thành tiền, tạm tính VND; badge header = tổng số lượng', async () => {
    const api = cartApi([cartLine(P1, 2), cartLine(P2, 1)], { latencyMs: 20 });
    setup(api);

    expect(await screen.findByTestId('cart-skeleton')).toBeInTheDocument();
    expect(await screen.findByRole('heading', { level: 2, name: P1.name })).toBeInTheDocument();
    expect(screen.queryByTestId('cart-skeleton')).not.toBeInTheDocument();

    // 2 × 110.000 + 1 × 120.000 = 340.000
    expect(line(P1.name).getByRole('link', { name: P1.name })).toHaveAttribute(
      'href',
      `/products/${P1.id}`,
    );
    expect(line(P1.name).getByLabelText(`Số lượng ${P1.name}`)).toHaveValue('2');
    expect(nbsp(screen.getByTestId('cart-subtotal').textContent)).toBe('340.000 ₫');
    expect(header().getByRole('link', { name: 'Giỏ hàng, 3 sản phẩm' })).toHaveAttribute(
      'href',
      '/cart',
    );
    expect(header().getByTestId('cart-badge')).toHaveTextContent('3');
    // Header và màn giỏ dùng chung key `cart` → chỉ một GET.
    expect(api.requests.filter((r) => r.method === 'GET')).toHaveLength(1);
  });

  it('giỏ trống → thông điệp + "Tiếp tục mua sắm" về trang chủ, không có badge', async () => {
    setup(cartApi());

    expect(await screen.findByText('Giỏ hàng của bạn đang trống')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Tiếp tục mua sắm' })).toHaveAttribute('href', '/');
    expect(header().getByRole('link', { name: 'Giỏ hàng, 0 sản phẩm' })).toBeInTheDocument();
    expect(header().queryByTestId('cart-badge')).not.toBeInTheDocument();
  });

  it('lỗi tải giỏ → thông báo + "Thử lại" tải lại được', async () => {
    const api = cartApi([cartLine(P1, 1)]);
    let failures = 2; // header + màn giỏ dùng chung một query → một request lỗi; dư cho chắc
    const { user } = setup(api, [
      http.get(CART_URL, () => {
        if (failures-- > 0) return new HttpResponse(null, { status: 500 });
        return undefined;
      }),
    ]);

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Không tải được giỏ hàng.');
    failures = 0;
    await user.click(within(alert).getByRole('button', { name: 'Thử lại' }));

    expect(await screen.findByRole('heading', { level: 2, name: P1.name })).toBeInTheDocument();
  });

  it('503 cart.unavailable → báo giỏ tạm thời không khả dụng', async () => {
    setup(cartApi(), [
      http.get(CART_URL, () =>
        HttpResponse.json(
          { title: 'Giỏ hàng tạm thời không khả dụng.', status: 503, code: 'cart.unavailable' },
          { status: 503 },
        ),
      ),
    ]);

    expect(await screen.findByRole('alert')).toHaveTextContent('Giỏ hàng tạm thời không khả dụng.');
  });

  it('"+" / "−" → PUT số lượng tuyệt đối; tạm tính và badge đổi theo', async () => {
    const api = cartApi([cartLine(P1, 2)]);
    const { user } = setup(api);
    await screen.findByRole('heading', { level: 2, name: P1.name });

    await user.click(line(P1.name).getByRole('button', { name: `Tăng số lượng ${P1.name}` }));
    // Optimistic: badge và ô số lượng đổi ngay, rồi khớp với server.
    expect(line(P1.name).getByLabelText(`Số lượng ${P1.name}`)).toHaveValue('3');
    await waitFor(() => {
      expect(nbsp(screen.getByTestId('cart-subtotal').textContent)).toBe('330.000 ₫');
    });
    expect(header().getByTestId('cart-badge')).toHaveTextContent('3');

    await user.click(line(P1.name).getByRole('button', { name: `Giảm số lượng ${P1.name}` }));
    await waitFor(() => {
      expect(api.current().totalQuantity).toBe(2);
    });
    expect(
      api.requests.filter((r) => r.method === 'PUT').map((r) => [r.productId, r.quantity]),
    ).toEqual([
      [P1.id, 3],
      [P1.id, 2],
    ]);
  });

  it('nút "−" tắt ở 1, "+" tắt ở 99 (giới hạn khớp backend)', async () => {
    setup(cartApi([cartLine(P1, 1), cartLine(P2, 99)]));
    await screen.findByRole('heading', { level: 2, name: P1.name });

    expect(line(P1.name).getByRole('button', { name: `Giảm số lượng ${P1.name}` })).toBeDisabled();
    expect(line(P2.name).getByRole('button', { name: `Tăng số lượng ${P2.name}` })).toBeDisabled();
  });

  it('gõ số lượng + Enter → PUT; số > 99 ép về 99; chữ / rỗng → giữ số cũ, không gửi', async () => {
    const api = cartApi([cartLine(P1, 2)]);
    const { user } = setup(api);
    await screen.findByRole('heading', { level: 2, name: P1.name });
    const input = () => line(P1.name).getByLabelText(`Số lượng ${P1.name}`);

    await user.clear(input());
    await user.type(input(), '5{Enter}');
    await waitFor(() => {
      expect(api.current().items[0]?.quantity).toBe(5);
    });
    expect(input()).toHaveFocus();

    await user.clear(input());
    await user.type(input(), '150{Enter}');
    await waitFor(() => {
      expect(api.current().items[0]?.quantity).toBe(99);
    });
    expect(input()).toHaveValue('99');

    const before = api.requests.length;
    await user.clear(input());
    await user.type(input(), 'ab');
    await user.tab();
    expect(input()).toHaveValue('99');
    expect(api.requests.filter((r) => r.method === 'PUT')).toHaveLength(2);
    expect(api.requests.length).toBe(before);
  });

  it('bỏ dòng → DELETE, dòng biến mất; bỏ dòng cuối → giỏ trống', async () => {
    const api = cartApi([cartLine(P1, 1), cartLine(P2, 2)]);
    const { user } = setup(api);
    await screen.findByRole('heading', { level: 2, name: P1.name });

    await user.click(line(P1.name).getByRole('button', { name: `Bỏ ${P1.name} khỏi giỏ` }));
    await waitFor(() => {
      expect(screen.queryByRole('heading', { level: 2, name: P1.name })).not.toBeInTheDocument();
    });
    expect(header().getByTestId('cart-badge')).toHaveTextContent('2');

    await user.click(line(P2.name).getByRole('button', { name: `Bỏ ${P2.name} khỏi giỏ` }));
    expect(await screen.findByText('Giỏ hàng của bạn đang trống')).toBeInTheDocument();
    expect(api.requests.filter((r) => r.method === 'DELETE').map((r) => r.productId)).toEqual([
      P1.id,
      P2.id,
    ]);
  });

  it('dòng unavailable: cảnh báo bằng chữ, không sửa số lượng, không tính vào tạm tính', async () => {
    const api = cartApi([cartLine(P1, 1), cartLine(P3, 2, true)]);
    const { user } = setup(api);
    await screen.findByRole('heading', { level: 2, name: P3.name });

    const gone = line(P3.name);
    expect(gone.getByText(/Sản phẩm này đã ngừng bán/u)).toBeInTheDocument();
    expect(gone.queryByLabelText(`Số lượng ${P3.name}`)).not.toBeInTheDocument();
    expect(gone.queryByRole('link', { name: P3.name })).not.toBeInTheDocument();
    expect(gone.getByText('Số lượng: 2')).toBeInTheDocument();
    // Chỉ dòng còn bán: 110.000. Badge vẫn đếm mọi dòng (1 + 2).
    expect(nbsp(screen.getByTestId('cart-subtotal').textContent)).toBe('110.000 ₫');
    expect(header().getByTestId('cart-badge')).toHaveTextContent('3');
    expect(screen.getByRole('alert')).toHaveTextContent('Giỏ có sản phẩm đã ngừng bán.');

    await user.click(gone.getByRole('button', { name: `Bỏ ${P3.name} khỏi giỏ` }));
    await waitFor(() => {
      expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    });
  });

  it('PUT 404 (dòng không còn trong giỏ) → rollback + toast, rồi tải lại giỏ', async () => {
    const api = cartApi([cartLine(P1, 2)]);
    const { user } = setup(api, [
      http.put(CART_ITEM_URL, () =>
        HttpResponse.json({ title: 'Not found', status: 404 }, { status: 404 }),
      ),
    ]);
    await screen.findByRole('heading', { level: 2, name: P1.name });
    // GET tải lại chậm → kiểm được rollback TRƯỚC khi refetch kịp sửa cache.
    server.use(
      http.get(CART_URL, async () => {
        await delay(300);
      }),
    );

    await user.click(line(P1.name).getByRole('button', { name: `Tăng số lượng ${P1.name}` }));

    expect(
      await screen.findByText('Sản phẩm không còn trong giỏ hàng. Giỏ đã được tải lại.'),
    ).toBeInTheDocument();
    expect(line(P1.name).getByLabelText(`Số lượng ${P1.name}`)).toHaveValue('2');
    expect(header().getByTestId('cart-badge')).toHaveTextContent('2');
    await waitFor(() => {
      expect(api.requests.filter((r) => r.method === 'GET')).toHaveLength(2);
    });
  });

  it('chưa đăng nhập vào /cart → chuyển sang /login', async () => {
    useAuthStore.getState().clear();
    const api = cartApi();
    const { router } = setup(api);

    expect(await screen.findByRole('heading', { name: 'Đăng nhập' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/login');
    expect(api.requests).toHaveLength(0);
  });

  it('tài khoản quản trị → thông báo không dùng giỏ, không gọi API giỏ', async () => {
    useAuthStore.getState().setSession(fakeAdminSession('token-admin'));
    const api = cartApi();
    setup(api);

    expect(await screen.findByText('Tài khoản quản trị không dùng giỏ hàng')).toBeInTheDocument();
    expect(header().queryByRole('link', { name: /Giỏ hàng/u })).not.toBeInTheDocument();
    expect(api.requests).toHaveLength(0);
  });
});
