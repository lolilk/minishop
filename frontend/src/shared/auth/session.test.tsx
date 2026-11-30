import { QueryClient } from '@tanstack/react-query';
import { render, renderHook, screen } from '@testing-library/react';
import { delay, http, HttpResponse } from 'msw';
import { StrictMode } from 'react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { AppProviders } from '@/app/providers';
import { useAuthStore } from '@/shared/auth/auth-store';
import { logout, restoreSession } from '@/shared/auth/session';
import { useAuthSession } from '@/shared/auth/use-auth-session';
import { fakeSession, openOtherTab, resetAuthStore } from '@/test/auth';
import { server } from '@/test/msw/server';

const REFRESH = '/api/v1/auth/refresh';

function AuthStatusProbe() {
  const status = useAuthStore((s) => s.status);
  const fullName = useAuthStore((s) => s.user?.fullName);
  return (
    <p>
      {status}
      {fullName ? ` — ${fullName}` : ''}
    </p>
  );
}

describe('phiên đăng nhập', () => {
  let otherTab: ReturnType<typeof openOtherTab>;

  beforeEach(() => {
    resetAuthStore();
    otherTab = openOtherTab();
  });

  afterEach(() => {
    otherTab.close();
    resetAuthStore();
  });

  it('tải lại trang (StrictMode) → gọi /auth/refresh đúng 1 lần và khôi phục phiên', async () => {
    let refreshCalls = 0;
    server.use(
      http.post(REFRESH, async () => {
        refreshCalls++;
        await delay(20);
        return HttpResponse.json(fakeSession('token-restored'));
      }),
    );

    render(
      <StrictMode>
        <AppProviders>
          <AuthStatusProbe />
        </AppProviders>
      </StrictMode>,
    );

    expect(screen.getByText('unknown')).toBeInTheDocument();
    expect(await screen.findByText('authenticated — Khách Test')).toBeInTheDocument();
    expect(refreshCalls).toBe(1);
    expect(useAuthStore.getState().accessToken).toBe('token-restored');
  });

  it('tải lại trang khi không còn cookie refresh → khách, không báo tab khác', async () => {
    server.use(
      http.post(REFRESH, () =>
        HttpResponse.json(
          { status: 401, title: 'Unauthorized', code: 'auth.invalid_refresh_token' },
          { status: 401 },
        ),
      ),
    );

    await restoreSession();

    expect(useAuthStore.getState()).toMatchObject({ accessToken: null, status: 'anonymous' });
    await delay(20);
    expect(otherTab.received).toEqual([]);
  });

  it('đã biết trạng thái phiên thì restoreSession không gọi lại /auth/refresh', async () => {
    useAuthStore.getState().setSession(fakeSession('token-old'));
    // Không có handler cho /auth/refresh: nếu bị gọi, MSW báo lỗi request không xử lý.
    await restoreSession();
    expect(useAuthStore.getState().accessToken).toBe('token-old');
  });

  it('đăng xuất → gọi /auth/logout, xoá phiên và báo tab khác', async () => {
    useAuthStore.getState().setSession(fakeSession('token-old'));
    let authorization: string | null = null;
    server.use(
      http.post('/api/v1/auth/logout', ({ request }) => {
        authorization = request.headers.get('Authorization');
        return new HttpResponse(null, { status: 204 });
      }),
    );

    await logout();

    expect(authorization).toBe('Bearer token-old');
    expect(useAuthStore.getState()).toMatchObject({
      accessToken: null,
      user: null,
      status: 'anonymous',
    });
    await vi.waitFor(() => {
      expect(otherTab.received).toEqual([{ type: 'logout' }]);
    });
  });

  it('đăng xuất vẫn xoá phiên khi gọi /auth/logout lỗi mạng', async () => {
    useAuthStore.getState().setSession(fakeSession('token-old'));
    server.use(http.post('/api/v1/auth/logout', () => HttpResponse.error()));

    await logout();

    expect(useAuthStore.getState().status).toBe('anonymous');
  });

  it('tab khác đăng xuất → tab này xoá phiên và xoá cache TanStack Query', async () => {
    useAuthStore.getState().setSession(fakeSession('token-old'));
    const queryClient = new QueryClient();
    queryClient.setQueryData(['cart'], { items: [1] });
    renderHook(() => {
      useAuthSession(queryClient);
    });

    otherTab.post({ type: 'logout' });

    await vi.waitFor(() => {
      expect(useAuthStore.getState().status).toBe('anonymous');
    });
    expect(useAuthStore.getState().accessToken).toBeNull();
    expect(queryClient.getQueryData(['cart'])).toBeUndefined();
  });
});
