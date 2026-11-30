import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse, type HttpHandler } from 'msw';
import { toast } from 'sonner';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { routes } from '@/app/routes';
import { usePendingCartAddStore } from '@/features/cart/pending-add';
import { useAuthStore } from '@/shared/auth';
import { fakeAdminSession, fakeSession, resetAuthStore } from '@/test/auth';
import { CART_ITEMS_URL, cartApi, cartLine, type CartApi } from '@/test/msw/cart';
import { catalogApi, makeProducts } from '@/test/msw/catalog';
import { server } from '@/test/msw/server';
import { renderRoutes } from '@/test/render';

const LOGIN = '/api/v1/auth/login';
const products = makeProducts();
function product(index: number) {
  const found = products[index];
  if (!found) throw new Error(`Không có sản phẩm thứ ${String(index)}`);
  return found;
}
const P3 = product(2);
/** Sắp xếp mặc định "mới nhất" → sản phẩm 15 nằm đầu trang 1. */
const P15 = product(14);

function setup(path: string, api: CartApi, overrides: HttpHandler[] = []) {
  server.use(...catalogApi(products).handlers, ...api.handlers);
  // Đăng ký sau → được ưu tiên hơn handler mặc định.
  if (overrides.length > 0) server.use(...overrides);
  const user = userEvent.setup();
  return { ...renderRoutes(routes, path, { toaster: true }), user };
}

function header() {
  return within(screen.getByRole('navigation', { name: 'Điều hướng chính' }));
}

function resetPending() {
  usePendingCartAddStore.setState({ pending: null });
}

describe('Nút "Thêm vào giỏ"', () => {
  beforeEach(() => {
    resetAuthStore();
    resetPending();
  });

  afterEach(() => {
    resetAuthStore();
    resetPending();
    // Store toast của sonner là singleton của module: không để toast của test này lọt sang test sau.
    toast.dismiss();
  });

  it('khách ở trang danh sách: thêm → POST quantity 1, badge header tăng, toast xác nhận', async () => {
    useAuthStore.getState().setSession(fakeSession('token-customer'));
    const api = cartApi([], { catalog: products });
    const { user } = setup('/', api);

    // Tên nút trong lưới có kèm tên sản phẩm (nhiều nút giống nhau).
    const add = await screen.findByRole('button', { name: `Thêm vào giỏ — ${P15.name}` });
    await waitFor(() => {
      expect(header().getByRole('link', { name: 'Giỏ hàng, 0 sản phẩm' })).toBeInTheDocument();
    });

    await user.click(add);
    expect(await screen.findByText(`Đã thêm “${P15.name}” vào giỏ hàng.`)).toBeInTheDocument();
    expect(header().getByTestId('cart-badge')).toHaveTextContent('1');

    await user.click(add);
    await waitFor(() => {
      expect(header().getByTestId('cart-badge')).toHaveTextContent('2');
    });
    expect(api.requests.filter((r) => r.method === 'POST')).toEqual([
      { method: 'POST', productId: P15.id, quantity: 1 },
      { method: 'POST', productId: P15.id, quantity: 1 },
    ]);
    expect(api.current().items).toEqual([cartLine(P15, 2)]);
  });

  it('409 quá giới hạn → toast câu của server, badge trả về như cũ (rollback)', async () => {
    useAuthStore.getState().setSession(fakeSession('token-customer'));
    const api = cartApi([cartLine(P3, 99)], { catalog: products });
    const { user } = setup(`/products/${P3.id}`, api);

    await waitFor(() => {
      expect(header().getByTestId('cart-badge')).toHaveTextContent('99');
    });
    await user.click(await screen.findByRole('button', { name: 'Thêm vào giỏ' }));

    expect(await screen.findByText('Mỗi sản phẩm tối đa 99 cái trong giỏ.')).toBeInTheDocument();
    await waitFor(() => {
      expect(header().getByTestId('cart-badge')).toHaveTextContent('99');
    });
  });

  it('404 (sản phẩm vừa bị ẩn) → toast "không còn bán"', async () => {
    useAuthStore.getState().setSession(fakeSession('token-customer'));
    const api = cartApi([], { catalog: products });
    const { user } = setup(`/products/${P3.id}`, api, [
      http.post(CART_ITEMS_URL, () =>
        HttpResponse.json({ title: 'Not found', status: 404 }, { status: 404 }),
      ),
    ]);

    await user.click(await screen.findByRole('button', { name: 'Thêm vào giỏ' }));
    expect(await screen.findByText('Sản phẩm này không còn bán.')).toBeInTheDocument();
  });

  it('chưa đăng nhập: bấm thêm → /login → đăng nhập xong quay lại trang sản phẩm và tự thêm vào giỏ', async () => {
    useAuthStore.setState({ status: 'anonymous' });
    server.use(http.post(LOGIN, () => HttpResponse.json(fakeSession('token-login'))));
    const api = cartApi([], { catalog: products });
    const { user, router } = setup(`/products/${P3.id}?ref=home`, api);

    await user.click(await screen.findByRole('button', { name: 'Thêm vào giỏ' }));
    expect(await screen.findByRole('heading', { name: 'Đăng nhập' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/login');
    expect(api.requests).toHaveLength(0);

    await user.type(screen.getByLabelText('Email'), 'khach@minishop.local');
    await user.type(screen.getByLabelText('Mật khẩu'), 'Customer@123456');
    await user.click(screen.getByRole('button', { name: 'Đăng nhập' }));

    expect(await screen.findByRole('heading', { level: 1, name: P3.name })).toBeInTheDocument();
    expect(router.state.location.pathname + router.state.location.search).toBe(
      `/products/${P3.id}?ref=home`,
    );
    expect(await screen.findByText(`Đã thêm “${P3.name}” vào giỏ hàng.`)).toBeInTheDocument();
    await waitFor(() => {
      expect(header().getByTestId('cart-badge')).toHaveTextContent('1');
    });
    expect(api.requests.filter((r) => r.method === 'POST')).toHaveLength(1);
    expect(usePendingCartAddStore.getState().pending).toBeNull();
  });

  it('chưa đăng nhập, sang /login rồi bỏ đi trang khác → không tự thêm sau này', async () => {
    useAuthStore.setState({ status: 'anonymous' });
    const api = cartApi([], { catalog: products });
    const { user, router } = setup(`/products/${P3.id}`, api);

    await user.click(await screen.findByRole('button', { name: 'Thêm vào giỏ' }));
    await screen.findByRole('heading', { name: 'Đăng nhập' });
    expect(usePendingCartAddStore.getState().pending).not.toBeNull();

    await router.navigate('/');
    await waitFor(() => {
      expect(usePendingCartAddStore.getState().pending).toBeNull();
    });
  });

  it('tài khoản quản trị: trang chi tiết không có nút, có dòng giải thích, không gọi API giỏ', async () => {
    useAuthStore.getState().setSession(fakeAdminSession('token-admin'));
    const api = cartApi([], { catalog: products });
    setup(`/products/${P3.id}`, api);

    expect(await screen.findByText('Tài khoản quản trị không dùng giỏ hàng.')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Thêm vào giỏ/u })).not.toBeInTheDocument();
    expect(api.requests).toHaveLength(0);
  });
});
