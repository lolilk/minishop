import { act, screen } from '@testing-library/react';
import type { RouteObject } from 'react-router';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { routes } from '@/app/routes';
import { RequireAuth, RequireRole } from '@/features/auth';
import { useAuthStore } from '@/shared/auth';
import { fakeAdminSession, fakeSession, resetAuthStore } from '@/test/auth';
import { renderRoutes } from '@/test/render';

const testRoutes: RouteObject[] = [
  { path: '/login', element: <h1>Màn đăng nhập</h1> },
  {
    element: <RequireAuth />,
    children: [{ path: '/orders', element: <h1>Đơn của tôi</h1> }],
  },
  {
    path: '/admin',
    element: <RequireRole requiredRole="Admin" />,
    children: [{ index: true, element: <h1>Khu quản trị</h1> }],
  },
];

describe('RequireAuth', () => {
  beforeEach(resetAuthStore);
  afterEach(resetAuthStore);

  it('khách (anonymous) → chuyển sang /login, nhớ trang cũ trong state.from', async () => {
    useAuthStore.setState({ status: 'anonymous' });
    const { router } = renderRoutes(testRoutes, '/orders?page=2#top');

    expect(await screen.findByRole('heading', { name: 'Màn đăng nhập' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/login');
    expect(router.state.location.state).toEqual({ from: '/orders?page=2#top' });
  });

  it('đang khôi phục phiên (unknown) → hiện splash, KHÔNG chuyển hướng; khôi phục xong thì vào trang', async () => {
    const { router } = renderRoutes(testRoutes, '/orders');

    expect(screen.getByRole('status')).toHaveTextContent('Đang kiểm tra phiên đăng nhập…');
    expect(router.state.location.pathname).toBe('/orders');
    expect(screen.queryByRole('heading', { name: 'Màn đăng nhập' })).not.toBeInTheDocument();

    act(() => {
      useAuthStore.getState().setSession(fakeSession('token-restored'));
    });

    expect(await screen.findByRole('heading', { name: 'Đơn của tôi' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/orders');
  });

  it('đã đăng nhập → hiển thị trang', async () => {
    useAuthStore.getState().setSession(fakeSession('token'));
    renderRoutes(testRoutes, '/orders');

    expect(await screen.findByRole('heading', { name: 'Đơn của tôi' })).toBeInTheDocument();
  });
});

describe('RequireRole("Admin")', () => {
  beforeEach(resetAuthStore);
  afterEach(resetAuthStore);

  it('Customer → trang 403, không thấy nội dung quản trị', async () => {
    useAuthStore.getState().setSession(fakeSession('token-customer'));
    const { router } = renderRoutes(testRoutes, '/admin');

    expect(
      await screen.findByRole('heading', { name: 'Bạn không có quyền truy cập trang này' }),
    ).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'Khu quản trị' })).not.toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/admin');
  });

  it('Admin → vào được', async () => {
    useAuthStore.getState().setSession(fakeAdminSession('token-admin'));
    renderRoutes(testRoutes, '/admin');

    expect(await screen.findByRole('heading', { name: 'Khu quản trị' })).toBeInTheDocument();
  });

  it('khách → chuyển sang /login; unknown → splash, không chuyển hướng', async () => {
    const { router } = renderRoutes(testRoutes, '/admin');
    expect(screen.getByRole('status')).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/admin');

    act(() => {
      useAuthStore.getState().clear();
    });

    expect(await screen.findByRole('heading', { name: 'Màn đăng nhập' })).toBeInTheDocument();
    expect(router.state.location.state).toEqual({ from: '/admin' });
  });

  it('route thật /admin của app: Customer bị chặn, Admin thấy trang quản trị', async () => {
    useAuthStore.getState().setSession(fakeSession('token-customer'));
    const first = renderRoutes(routes, '/admin');
    expect(
      await screen.findByRole('heading', { name: 'Bạn không có quyền truy cập trang này' }),
    ).toBeInTheDocument();
    first.unmount();

    useAuthStore.getState().setSession(fakeAdminSession('token-admin'));
    renderRoutes(routes, '/admin');
    expect(await screen.findByRole('heading', { name: 'Trang quản trị' })).toBeInTheDocument();
  });
});
