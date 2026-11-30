import { useQuery, useQueryClient, type QueryClient } from '@tanstack/react-query';
import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { useEffect } from 'react';
import type { RouteObject } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { RootLayout } from '@/app/layouts/RootLayout';
import { useAuthStore } from '@/shared/auth';
import { fakeAdminSession, fakeSession, openOtherTab, resetAuthStore } from '@/test/auth';
import { cartApi } from '@/test/msw/cart';
import { server } from '@/test/msw/server';
import { renderApp } from '@/test/render';

const LOGOUT = '/api/v1/auth/logout';

let capturedClient: QueryClient | undefined;

/** Trang giả có dữ liệu riêng của người dùng trong cache TanStack Query. */
function MyDataPage() {
  const client = useQueryClient();
  useEffect(() => {
    capturedClient = client;
  }, [client]);
  const { data } = useQuery({ queryKey: ['my-orders'], queryFn: () => Promise.resolve('đơn #1') });
  return <h1>Trang của tôi {data}</h1>;
}

const testRoutes: RouteObject[] = [
  {
    element: <RootLayout />,
    children: [
      { path: '/', element: <h1>Trang chủ</h1> },
      { path: '/me', element: <MyDataPage /> },
    ],
  },
];

function header() {
  return within(screen.getByRole('navigation', { name: 'Điều hướng chính' }));
}

describe('Header: trạng thái đăng nhập và Đăng xuất', () => {
  let otherTab: ReturnType<typeof openOtherTab>;

  beforeEach(() => {
    resetAuthStore();
    // Header của khách có liên kết Giỏ hàng (badge) → gọi GET /cart.
    server.use(...cartApi().handlers);
    otherTab = openOtherTab();
    capturedClient = undefined;
  });

  afterEach(() => {
    otherTab.close();
    resetAuthStore();
  });

  it('khách thấy Đăng nhập / Đăng ký, không có nút Đăng xuất', async () => {
    useAuthStore.setState({ status: 'anonymous' });
    renderApp(testRoutes, '/');

    expect(await header().findByRole('link', { name: 'Đăng nhập' })).toBeInTheDocument();
    expect(header().getByRole('link', { name: 'Đăng ký' })).toBeInTheDocument();
    expect(header().queryByRole('button', { name: 'Đăng xuất' })).not.toBeInTheDocument();
  });

  it('Admin thấy liên kết Quản trị; Customer thì không', async () => {
    useAuthStore.getState().setSession(fakeAdminSession('token-admin'));
    const admin = renderApp(testRoutes, '/');
    expect(await header().findByRole('link', { name: 'Quản trị' })).toBeInTheDocument();
    expect(header().getByText('Quản trị Test')).toBeInTheDocument();
    admin.unmount();

    useAuthStore.getState().setSession(fakeSession('token-customer'));
    renderApp(testRoutes, '/');
    expect(await header().findByText('Khách Test')).toBeInTheDocument();
    expect(header().queryByRole('link', { name: 'Quản trị' })).not.toBeInTheDocument();
  });

  it('tài khoản chưa có họ tên → hiện email thay cho tên trống', async () => {
    const session = fakeAdminSession('token-admin');
    useAuthStore.getState().setSession({ ...session, user: { ...session.user, fullName: '' } });
    renderApp(testRoutes, '/');

    expect(await header().findByText('admin@minishop.local')).toBeInTheDocument();
  });

  it('Đăng xuất → gọi /auth/logout, xoá token + cache, báo tab khác, về trang chủ', async () => {
    let authorization: string | null = null;
    server.use(
      http.post(LOGOUT, ({ request }) => {
        authorization = request.headers.get('Authorization');
        return new HttpResponse(null, { status: 204 });
      }),
    );
    useAuthStore.getState().setSession(fakeSession('token-current'));
    const user = userEvent.setup();
    const { router } = renderApp(testRoutes, '/me');

    expect(
      await screen.findByRole('heading', { name: 'Trang của tôi đơn #1' }),
    ).toBeInTheDocument();
    expect(capturedClient?.getQueryData(['my-orders'])).toBe('đơn #1');

    await user.click(header().getByRole('button', { name: 'Đăng xuất' }));

    expect(await header().findByRole('link', { name: 'Đăng nhập' })).toBeInTheDocument();
    expect(authorization).toBe('Bearer token-current');
    expect(useAuthStore.getState()).toMatchObject({
      accessToken: null,
      user: null,
      status: 'anonymous',
    });
    expect(capturedClient?.getQueryCache().getAll()).toHaveLength(0);
    expect(router.state.location.pathname).toBe('/');
    await vi.waitFor(() => {
      expect(otherTab.received).toEqual([{ type: 'logout' }]);
    });
  });
});
