import { screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { delay, http, HttpResponse } from 'msw';
import type { RouteObject } from 'react-router';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { routes } from '@/app/routes';
import { RequireAuth } from '@/features/auth';
import { Component as LoginPage } from '@/features/auth/LoginPage';
import { useAuthStore } from '@/shared/auth';
import { fakeSession, resetAuthStore } from '@/test/auth';
import { server } from '@/test/msw/server';
import { renderRoutes } from '@/test/render';

const LOGIN = '/api/v1/auth/login';

/** Cây route nhỏ: một trang cần đăng nhập + màn Đăng nhập thật. */
const guardedRoutes: RouteObject[] = [
  { path: '/', element: <h1>Trang chủ</h1> },
  { path: '/login', element: <LoginPage /> },
  {
    element: <RequireAuth />,
    children: [{ path: '/orders', element: <h1>Đơn của tôi</h1> }],
  },
];

async function submitLogin(user: ReturnType<typeof userEvent.setup>, password = 'Customer@123456') {
  await user.type(await screen.findByLabelText('Email'), 'khach@minishop.local');
  await user.type(screen.getByLabelText('Mật khẩu'), password);
  await user.click(screen.getByRole('button', { name: 'Đăng nhập' }));
}

describe('Màn Đăng nhập', () => {
  beforeEach(() => {
    resetAuthStore();
    useAuthStore.setState({ status: 'anonymous' });
  });

  afterEach(() => {
    resetAuthStore();
  });

  it('vào trang cần đăng nhập → bị chuyển sang /login → đăng nhập xong quay lại đúng trang đó', async () => {
    let loginBody: unknown;
    server.use(
      http.post(LOGIN, async ({ request }) => {
        loginBody = await request.json();
        // Đủ lâu để kịp thấy trạng thái "đang gửi" cả khi máy chạy test đang tải nặng.
        await delay(200);
        return HttpResponse.json(fakeSession('token-login'));
      }),
    );
    const user = userEvent.setup();
    const { router } = renderRoutes(guardedRoutes, '/orders?page=2');

    expect(await screen.findByRole('heading', { name: 'Đăng nhập' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/login');

    await submitLogin(user);
    // Trong lúc gửi: nút bị khoá và đổi nhãn (chống bấm trùng).
    expect(screen.getByRole('button', { name: 'Đang đăng nhập…' })).toBeDisabled();

    expect(await screen.findByRole('heading', { name: 'Đơn của tôi' })).toBeInTheDocument();
    expect(router.state.location.pathname + router.state.location.search).toBe('/orders?page=2');
    expect(useAuthStore.getState()).toMatchObject({
      accessToken: 'token-login',
      status: 'authenticated',
    });
    expect(loginBody).toEqual({ email: 'khach@minishop.local', password: 'Customer@123456' });
  });

  it('state.from trỏ ra ngoài (open redirect) → về trang chủ', async () => {
    server.use(http.post(LOGIN, () => HttpResponse.json(fakeSession('token-login'))));
    const user = userEvent.setup();
    const { router } = renderRoutes(guardedRoutes, {
      pathname: '/login',
      state: { from: '//evil.example/phish' },
    });

    await submitLogin(user);

    expect(await screen.findByRole('heading', { name: 'Trang chủ' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/');
  });

  it('sai thông tin (401 auth.invalid_credentials) → thông báo chung, không gắn vào ô nào', async () => {
    server.use(
      http.post(LOGIN, () =>
        HttpResponse.json(
          { status: 401, title: 'Unauthorized', code: 'auth.invalid_credentials' },
          { status: 401 },
        ),
      ),
    );
    const user = userEvent.setup();
    renderRoutes(routes, '/login');

    await submitLogin(user, 'SaiMatKhau@1');

    expect(await screen.findByRole('alert')).toHaveTextContent('Email hoặc mật khẩu không đúng.');
    expect(screen.getByLabelText('Email')).not.toHaveAttribute('aria-invalid');
    expect(screen.getByLabelText('Mật khẩu')).not.toHaveAttribute('aria-invalid');
    expect(useAuthStore.getState().status).toBe('anonymous');
  });

  it('bị giới hạn tần suất (429 + Retry-After) → báo thử lại sau bao nhiêu giây', async () => {
    server.use(
      http.post(LOGIN, () =>
        HttpResponse.json(
          { status: 429, title: 'Too Many Requests' },
          { status: 429, headers: { 'Retry-After': '60' } },
        ),
      ),
    );
    const user = userEvent.setup();
    renderRoutes(routes, '/login');

    await submitLogin(user);

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Bạn đã thử đăng nhập quá nhiều lần. Vui lòng thử lại sau 60 giây.',
    );
  });

  it('bỏ trống → lỗi Zod dưới từng ô, không gửi request', async () => {
    const user = userEvent.setup();
    renderRoutes(routes, '/login');

    await user.click(await screen.findByRole('button', { name: 'Đăng nhập' }));

    expect(await screen.findByText('Vui lòng nhập email.')).toBeInTheDocument();
    expect(screen.getByText('Vui lòng nhập mật khẩu.')).toBeInTheDocument();
    expect(screen.getByLabelText('Email')).toHaveFocus();
  });
});
