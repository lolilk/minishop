import { screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { routes } from '@/app/routes';
import { http as apiHttp, httpClient } from '@/shared/api/http';
import { useAuthStore } from '@/shared/auth/auth-store';
import { fakeSession, resetAuthStore } from '@/test/auth';
import { server } from '@/test/msw/server';
import { renderRoutes } from '@/test/render';

/**
 * Bổ sung ở cổng G2: access token chỉ sống trong bộ nhớ, client gửi cookie refresh (withCredentials),
 * và interceptor không lặp vô hạn khi request gửi lại vẫn bị 401.
 */
describe('bảo mật token phía client', () => {
  beforeEach(() => {
    resetAuthStore();
    localStorage.clear();
    sessionStorage.clear();
  });

  afterEach(() => {
    resetAuthStore();
    localStorage.clear();
    sessionStorage.clear();
  });

  it('đăng nhập qua màn thật → access token không nằm trong localStorage, sessionStorage hay document.cookie', async () => {
    useAuthStore.setState({ status: 'anonymous' });
    const secret = 'access-token-should-stay-in-memory';
    server.use(http.post('/api/v1/auth/login', () => HttpResponse.json(fakeSession(secret))));
    const user = userEvent.setup();
    renderRoutes(routes, '/login');

    await user.type(await screen.findByLabelText('Email'), 'khach@minishop.local');
    await user.type(screen.getByLabelText('Mật khẩu'), 'Customer@123456');
    await user.click(screen.getByRole('button', { name: 'Đăng nhập' }));

    await screen.findByRole('button', { name: 'Đăng xuất' });
    expect(useAuthStore.getState().accessToken).toBe(secret);
    const persisted = [
      ...Object.keys(localStorage).map((k) => `${k}=${localStorage.getItem(k) ?? ''}`),
      ...Object.keys(sessionStorage).map((k) => `${k}=${sessionStorage.getItem(k) ?? ''}`),
      document.cookie,
    ].join('\n');
    expect(persisted).not.toContain(secret);
  });

  it('axios instance gửi kèm cookie (withCredentials) để /auth/refresh nhận được cookie HttpOnly', () => {
    expect(apiHttp.defaults.withCredentials).toBe(true);
  });

  it('request gửi lại sau refresh vẫn 401 → trả lỗi, không refresh lần hai (không lặp vô hạn)', async () => {
    useAuthStore.getState().setSession(fakeSession('token-old'));
    let refreshCalls = 0;
    let endpointCalls = 0;
    server.use(
      http.post('/api/v1/auth/refresh', () => {
        refreshCalls++;
        return HttpResponse.json(fakeSession('token-new'));
      }),
      http.get('/api/v1/always-401', () => {
        endpointCalls++;
        return HttpResponse.json({ status: 401, title: 'Unauthorized' }, { status: 401 });
      }),
    );

    await expect(httpClient({ url: '/api/v1/always-401', method: 'GET' })).rejects.toMatchObject({
      response: { status: 401 },
    });

    expect(refreshCalls).toBe(1);
    expect(endpointCalls).toBe(2);
  });
});
