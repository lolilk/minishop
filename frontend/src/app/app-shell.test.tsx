import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { RouteObject } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { RootLayout } from '@/app/layouts/RootLayout';
import { AppProviders } from '@/app/providers';
import { RouteError } from '@/app/RouteError';
import { routes } from '@/app/routes';
import { useAuthStore } from '@/shared/auth';
import { browser } from '@/shared/lib/browser';
import { resetAuthStore } from '@/test/auth';
import { catalogApi, makeProducts } from '@/test/msw/catalog';
import { server } from '@/test/msw/server';
import { renderRoutes } from '@/test/render';

/** Component ném lỗi khi render cho tới khi `broken.value = false`. */
const broken = { value: true };
function Boom() {
  if (broken.value) throw new Error('chi tiết nội bộ không được lộ ra');
  return <h1>Đã hồi phục</h1>;
}

function shellRoutes(child: RouteObject): RouteObject[] {
  return [{ element: <RootLayout />, errorElement: <RouteError />, children: [child] }];
}

describe('Khung app: Error Boundary, lỗi route, skip link, title', () => {
  beforeEach(() => {
    resetAuthStore();
    useAuthStore.setState({ status: 'anonymous' }); // không gọi /auth/refresh
    broken.value = true;
    document.title = 'MiniShop';
    // React ghi lỗi render ra console.error — tắt cho gọn output (hành vi vẫn được assert).
    vi.spyOn(console, 'error').mockImplementation(() => undefined);
  });
  afterEach(() => {
    vi.restoreAllMocks();
    resetAuthStore();
  });

  it('lỗi render trong trang → fallback trong layout (header còn), không lộ error.message; "Thử lại" hồi phục', async () => {
    const user = userEvent.setup();
    renderRoutes(shellRoutes({ path: '/', element: <Boom /> }));

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Đã có lỗi xảy ra');
    expect(alert).not.toHaveTextContent('chi tiết nội bộ');
    expect(screen.getByRole('navigation', { name: 'Điều hướng chính' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Về trang chủ' })).toHaveAttribute('href', '/');
    await waitFor(() => {
      expect(document.title).toBe('Đã có lỗi xảy ra · MiniShop');
    });

    broken.value = false;
    await user.click(screen.getByRole('button', { name: 'Thử lại' }));

    expect(await screen.findByRole('heading', { name: 'Đã hồi phục' })).toBeInTheDocument();
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });

  it('Error Boundary của layout tự reset khi chuyển route', async () => {
    const { router } = renderRoutes(
      shellRoutes({
        children: [
          { path: '/', element: <Boom /> },
          { path: '/khac', element: <h1>Trang khác</h1> },
        ],
      }),
    );
    await screen.findByRole('alert');

    await router.navigate('/khac');

    expect(await screen.findByRole('heading', { name: 'Trang khác' })).toBeInTheDocument();
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });

  it('Error Boundary toàn app (AppProviders) bắt lỗi ngoài router, có "Thử lại" và "Về trang chủ"', async () => {
    const user = userEvent.setup();
    render(
      <AppProviders>
        <Boom />
      </AppProviders>,
    );

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Đã có lỗi xảy ra' }),
    ).toBeVisible();
    expect(screen.getByRole('link', { name: 'Về trang chủ' })).toHaveAttribute('href', '/');

    broken.value = false;
    await user.click(screen.getByRole('button', { name: 'Thử lại' }));
    expect(await screen.findByRole('heading', { name: 'Đã hồi phục' })).toBeInTheDocument();
  });

  it('nạp chunk route thất bại → errorElement: "Thử lại" tải lại trang, có "Về trang chủ"', async () => {
    const user = userEvent.setup();
    const reload = vi.spyOn(browser, 'reload').mockImplementation(() => undefined);
    renderRoutes(
      shellRoutes({
        path: '/',
        lazy: () => Promise.reject(new Error('Failed to fetch dynamically imported module')),
      }),
    );

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Không tải được trang này');
    expect(alert).not.toHaveTextContent('dynamically imported');
    await waitFor(() => {
      expect(document.title).toBe('Không tải được trang · MiniShop');
    });

    await user.click(screen.getByRole('button', { name: 'Thử lại' }));
    expect(reload).toHaveBeenCalledTimes(1);
    expect(screen.getByRole('link', { name: 'Về trang chủ' })).toHaveAttribute('href', '/');
  });

  it('skip link là điểm Tab đầu tiên và trỏ tới <main> nhận được focus', async () => {
    server.use(...catalogApi().handlers);
    const user = userEvent.setup();
    renderRoutes(routes, '/');
    await screen.findByRole('heading', { level: 1, name: 'Sản phẩm' });

    await user.tab();

    const skip = screen.getByRole('link', { name: 'Bỏ qua tới nội dung chính' });
    expect(skip).toHaveFocus();
    expect(skip).toHaveAttribute('href', '#main-content');
    const main = screen.getByRole('main');
    expect(main).toHaveAttribute('id', 'main-content');
    expect(main).toHaveAttribute('tabindex', '-1');
    main.focus();
    expect(main).toHaveFocus();
  });

  it('document.title đổi theo route (gồm tên sản phẩm ở trang chi tiết và trang 404)', async () => {
    server.use(...catalogApi().handlers);
    const { router } = renderRoutes(routes, '/');
    await waitFor(() => {
      expect(document.title).toBe('Sản phẩm · MiniShop');
    });

    await router.navigate('/login');
    await waitFor(() => {
      expect(document.title).toBe('Đăng nhập · MiniShop');
    });

    await router.navigate('/register');
    await waitFor(() => {
      expect(document.title).toBe('Đăng ký · MiniShop');
    });

    const first = makeProducts()[0];
    if (!first) throw new Error('thiếu dữ liệu mẫu');
    await router.navigate(`/products/${first.id}`);
    await waitFor(() => {
      expect(document.title).toBe(`${first.name} · MiniShop`);
    });

    await router.navigate('/khong-ton-tai');
    await waitFor(() => {
      expect(document.title).toBe('Không tìm thấy trang · MiniShop');
    });
  });
});

describe('Lazy load', () => {
  /** Route lá (có path/index, không có children) phải là `lazy`, không gắn `element` tĩnh vào bundle đầu. */
  function leaves(list: RouteObject[]): RouteObject[] {
    return list.flatMap((r) => (r.children ? leaves(r.children) : [r]));
  }

  it('mọi trang trong cây route đều nạp lazy', () => {
    const pages = leaves(routes);
    expect(pages.length).toBeGreaterThanOrEqual(14); // 11 màn + trang chủ admin + chi tiết đơn admin + 404
    for (const page of pages) {
      expect(page.lazy, `route ${page.path ?? '(index)'}`).toBeTypeOf('function');
      expect(page.element, `route ${page.path ?? '(index)'}`).toBeUndefined();
    }
  });
});
