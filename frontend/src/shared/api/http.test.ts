import { delay, http, HttpResponse } from 'msw';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { login } from '@/shared/api/generated/auth/auth';
import { httpClient } from '@/shared/api/http';
import { useAuthStore } from '@/shared/auth/auth-store';
import { REFRESH_LOCK_NAME } from '@/shared/auth/refresh-lock';
import { fakeSession, openOtherTab, resetAuthStore } from '@/test/auth';
import { server } from '@/test/msw/server';

const REFRESH = '/api/v1/auth/refresh';

/** Endpoint cần đăng nhập giả lập: chỉ chấp nhận token `token-new`, còn lại 401. */
function protectedEndpoint(calls: Map<string, number>) {
  return http.get('/api/v1/things/:id', ({ request, params }) => {
    const id = String(params.id);
    calls.set(id, (calls.get(id) ?? 0) + 1);
    return request.headers.get('Authorization') === 'Bearer token-new'
      ? HttpResponse.json({ id })
      : HttpResponse.json({ status: 401, title: 'Unauthorized' }, { status: 401 });
  });
}

function getThing(id: string) {
  return httpClient<{ id: string }>({ url: `/api/v1/things/${id}`, method: 'GET' });
}

describe('interceptor refresh khi 401', () => {
  let otherTab: ReturnType<typeof openOtherTab>;

  beforeEach(() => {
    resetAuthStore();
    useAuthStore.getState().setSession(fakeSession('token-old'));
    otherTab = openOtherTab();
  });

  afterEach(() => {
    otherTab.close();
    resetAuthStore();
  });

  it('5 request cùng nhận 401 chỉ gọi refresh 1 lần rồi gửi lại cả 5', async () => {
    let refreshCalls = 0;
    const calls = new Map<string, number>();
    server.use(
      http.post(REFRESH, async () => {
        refreshCalls++;
        await delay(20);
        return HttpResponse.json(fakeSession('token-new'));
      }),
      protectedEndpoint(calls),
    );

    const ids = ['1', '2', '3', '4', '5'];
    const results = await Promise.all(ids.map(getThing));

    expect(refreshCalls).toBe(1);
    expect(results).toEqual(ids.map((id) => ({ id })));
    // Mỗi request: 1 lần bị 401 + 1 lần gửi lại thành công.
    expect(Object.fromEntries(calls)).toEqual(Object.fromEntries(ids.map((id) => [id, 2])));
    expect(useAuthStore.getState()).toMatchObject({
      accessToken: 'token-new',
      status: 'authenticated',
    });
  });

  it('refresh bị từ chối → mọi request lỗi 401, xoá phiên và báo tab khác đăng xuất', async () => {
    let refreshCalls = 0;
    const calls = new Map<string, number>();
    server.use(
      http.post(REFRESH, async () => {
        refreshCalls++;
        await delay(20);
        return HttpResponse.json(
          { status: 401, title: 'Unauthorized', code: 'auth.invalid_refresh_token' },
          { status: 401 },
        );
      }),
      protectedEndpoint(calls),
    );

    const results = await Promise.allSettled([getThing('1'), getThing('2'), getThing('3')]);

    expect(refreshCalls).toBe(1);
    for (const result of results) {
      expect(result).toMatchObject({ status: 'rejected', reason: { response: { status: 401 } } });
    }
    // Không gửi lại khi refresh thất bại.
    expect(Object.fromEntries(calls)).toEqual({ '1': 1, '2': 1, '3': 1 });
    expect(useAuthStore.getState()).toMatchObject({
      accessToken: null,
      user: null,
      status: 'anonymous',
    });
    await vi.waitFor(() => {
      expect(otherTab.received).toEqual([{ type: 'logout' }]);
    });
  });

  it('refresh lỗi mạng → request lỗi nhưng KHÔNG xoá phiên (lỗi tạm thời)', async () => {
    server.use(
      http.post(REFRESH, () => HttpResponse.error()),
      protectedEndpoint(new Map()),
    );

    await expect(getThing('1')).rejects.toMatchObject({ response: { status: 401 } });

    expect(useAuthStore.getState()).toMatchObject({
      accessToken: 'token-old',
      status: 'authenticated',
    });
  });

  it('401 từ /auth/login không kích hoạt refresh', async () => {
    let refreshCalls = 0;
    server.use(
      http.post(REFRESH, () => {
        refreshCalls++;
        return HttpResponse.json(fakeSession('token-new'));
      }),
      http.post('/api/v1/auth/login', () =>
        HttpResponse.json(
          { status: 401, title: 'Unauthorized', code: 'auth.invalid_credentials' },
          { status: 401 },
        ),
      ),
    );

    await expect(login({ email: 'a@b.c', password: 'sai' })).rejects.toMatchObject({
      response: { status: 401, data: { code: 'auth.invalid_credentials' } },
    });
    expect(refreshCalls).toBe(0);
  });

  it('gửi kèm access token hiện tại trong header Authorization', async () => {
    useAuthStore.getState().setSession(fakeSession('token-new'));
    server.use(protectedEndpoint(new Map()));

    await expect(getThing('7')).resolves.toEqual({ id: '7' });
  });

  it('dùng Web Locks quanh lời gọi refresh khi trình duyệt hỗ trợ', async () => {
    const request = vi.fn((_name: string, _options: LockOptions, task: () => Promise<unknown>) =>
      task(),
    );
    Object.defineProperty(navigator, 'locks', { value: { request }, configurable: true });
    server.use(
      http.post(REFRESH, () => HttpResponse.json(fakeSession('token-new'))),
      protectedEndpoint(new Map()),
    );

    try {
      await expect(getThing('1')).resolves.toEqual({ id: '1' });
      expect(request).toHaveBeenCalledTimes(1);
      expect(request).toHaveBeenCalledWith(
        REFRESH_LOCK_NAME,
        { mode: 'exclusive' },
        expect.any(Function),
      );
    } finally {
      Reflect.deleteProperty(navigator, 'locks');
    }
  });
});
