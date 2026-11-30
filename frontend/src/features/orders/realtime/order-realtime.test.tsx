import { QueryClient } from '@tanstack/react-query';
import { act, renderHook, screen, within } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import type { ReactNode } from 'react';
import { toast, Toaster } from 'sonner';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { routes } from '@/app/routes';
import { ORDER_HUB_URL, ORDER_STATUS_CHANGED } from '@/features/orders/realtime/order-events';
import { useOrderStatusRealtime } from '@/features/orders/realtime/use-order-status-realtime';
import type {
  MyOrderDetailDto,
  OrderStatus,
  PagedResultOfMyOrderSummaryDto,
} from '@/shared/api/generated/model';
import { useAuthStore } from '@/shared/auth';
import { qk } from '@/shared/lib/query-keys';
import { fakeAdminSession, fakeSession, resetAuthStore } from '@/test/auth';
import { cartApi } from '@/test/msw/cart';
import { server } from '@/test/msw/server';
import { renderApp } from '@/test/render';
import { fakeSignalR, type FakeHubConnection } from '@/test/signalr';

const ORDER_ID = '0193a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b';
const OCCURRED_AT = '2026-11-22T03:15:00.1234567Z';

function event(status: OrderStatus, orderId = ORDER_ID) {
  return { orderId, status, occurredAt: OCCURRED_AT };
}

function detail(status: OrderStatus): MyOrderDetailDto {
  return {
    id: ORDER_ID,
    status,
    total: 250000,
    createdAt: '2026-11-22T03:00:00Z',
    updatedAt: null,
    shipping: { recipientName: 'Nguyễn Văn A', phone: '0901234567', address: '12 Lê Lợi, Q1' },
    items: [
      {
        productId: 'p1',
        productName: 'Áo thun',
        unitPrice: 250000,
        quantity: 1,
        lineTotal: 250000,
      },
    ],
    canCancel: status === 'New',
  };
}

/** JWT không ký, chỉ có `exp` (giây) — đủ để kiểm logic "token sắp hết hạn". */
function jwtExpiringIn(seconds: number): string {
  const b64url = (value: object) =>
    btoa(JSON.stringify(value)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  const exp = Math.floor(Date.now() / 1000) + seconds;
  return `${b64url({ alg: 'HS256', typ: 'JWT' })}.${b64url({ sub: 'u1', exp })}.sig`;
}

function renderRealtime({ strict = false }: { strict?: boolean } = {}) {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const wrapper = ({ children }: { children: ReactNode }) => (
    <>
      {children}
      <Toaster />
    </>
  );
  const result = renderHook(
    () => {
      useOrderStatusRealtime(queryClient);
    },
    // reactStrictMode (không bọc <StrictMode> trong wrapper: cách đó không chạy effect của hook 2 lần).
    { wrapper, reactStrictMode: strict },
  );
  return { queryClient, ...result };
}

/** Chờ chunk realtime (`import()` trong hook) tải xong và `start()` chạy. */
async function settle(): Promise<void> {
  await act(async () => {
    await vi.dynamicImportSettled();
  });
}

function onlyConnection(): FakeHubConnection {
  expect(fakeSignalR.connections).toHaveLength(1);
  const [connection] = fakeSignalR.connections;
  if (connection === undefined) throw new Error('không có kết nối');
  return connection;
}

function seedDetail(queryClient: QueryClient, status: OrderStatus): void {
  queryClient.setQueryData(qk.myOrders.detail(ORDER_ID), detail(status));
}

function isDetailInvalidated(queryClient: QueryClient): boolean {
  return queryClient.getQueryState(qk.myOrders.detail(ORDER_ID))?.isInvalidated ?? false;
}

beforeEach(() => {
  resetAuthStore();
});

afterEach(() => {
  resetAuthStore();
  toast.dismiss();
  vi.restoreAllMocks();
  vi.useRealTimers();
});

describe('kết nối hub theo phiên', () => {
  it('chưa đăng nhập hoặc đang khôi phục phiên → không kết nối', async () => {
    renderRealtime();
    await settle();
    act(() => {
      useAuthStore.getState().clear();
    });
    await settle();
    expect(fakeSignalR.connections).toHaveLength(0);
  });

  it('admin đăng nhập → không kết nối', async () => {
    useAuthStore.getState().setSession(fakeAdminSession('tok-admin'));
    renderRealtime();
    await settle();
    expect(fakeSignalR.connections).toHaveLength(0);
  });

  it('khách đăng nhập → 1 kết nối tới hub đơn, đã start, tự reconnect không bỏ cuộc', async () => {
    useAuthStore.getState().setSession(fakeSession('tok-1'));
    renderRealtime();
    await settle();

    const connection = onlyConnection();
    expect(connection.url).toBe(ORDER_HUB_URL);
    expect(connection.startCalls).toBe(1);
    expect(fakeSignalR.active()).toEqual([connection]);
    const policy = connection.retryPolicy;
    expect(policy?.nextRetryDelayInMilliseconds({ previousRetryCount: 0 })).toBe(0);
    expect(policy?.nextRetryDelayInMilliseconds({ previousRetryCount: 1000 })).toBe(30_000);
  });

  it('StrictMode (effect chạy 2 lần) → chỉ còn đúng 1 kết nối mở', async () => {
    useAuthStore.getState().setSession(fakeSession('tok-1'));
    renderRealtime({ strict: true });
    await settle();
    // Lần effect đầu bị cleanup trước khi chunk SignalR tải xong → không dựng kết nối thừa.
    expect(fakeSignalR.connections).toHaveLength(1);
    expect(fakeSignalR.active()).toHaveLength(1);
  });

  it('accessTokenFactory đọc token mới nhất từ store; xoay vòng token không làm đứt kết nối', async () => {
    useAuthStore.getState().setSession(fakeSession('tok-1'));
    renderRealtime();
    await settle();
    const connection = onlyConnection();
    const factory = connection.options.accessTokenFactory;
    if (factory === undefined) throw new Error('thiếu accessTokenFactory');

    expect(await factory()).toBe('tok-1');
    act(() => {
      useAuthStore.getState().setSession(fakeSession('tok-2'));
    });
    await settle();
    expect(await factory()).toBe('tok-2');
    expect(onlyConnection().stopCalls).toBe(0);
  });

  it('token sắp hết hạn → refresh trước khi kết nối lại (lấy token mới)', async () => {
    let refreshCalls = 0;
    server.use(
      http.post('/api/v1/auth/refresh', () => {
        refreshCalls += 1;
        return HttpResponse.json(fakeSession('tok-refreshed'));
      }),
    );
    const expiring = jwtExpiringIn(5);
    useAuthStore.getState().setSession(fakeSession(expiring));
    renderRealtime();
    await settle();
    const factory = onlyConnection().options.accessTokenFactory;
    if (factory === undefined) throw new Error('thiếu accessTokenFactory');

    let token = '';
    await act(async () => {
      token = await factory();
    });
    expect(token).toBe('tok-refreshed');
    expect(refreshCalls).toBe(1);
    expect(useAuthStore.getState().accessToken).toBe('tok-refreshed');
  });

  it('token còn hạn dài → không refresh', async () => {
    const fresh = jwtExpiringIn(15 * 60);
    useAuthStore.getState().setSession(fakeSession(fresh));
    renderRealtime();
    await settle();
    const factory = onlyConnection().options.accessTokenFactory;
    // Không khai báo handler /auth/refresh: nếu có request, MSW báo lỗi (onUnhandledFrame: 'error').
    expect(await factory?.()).toBe(fresh);
  });

  it('đăng xuất → stop kết nối', async () => {
    useAuthStore.getState().setSession(fakeSession('tok-1'));
    renderRealtime();
    await settle();
    const connection = onlyConnection();

    act(() => {
      useAuthStore.getState().clear();
    });
    expect(connection.stopCalls).toBe(1);
    expect(fakeSignalR.active()).toHaveLength(0);
  });

  it('đổi sang tài khoản khách khác → đóng kết nối cũ, mở kết nối mới', async () => {
    useAuthStore.getState().setSession(fakeSession('tok-1'));
    renderRealtime();
    await settle();
    const first = onlyConnection();

    const other = fakeSession('tok-other');
    act(() => {
      useAuthStore.getState().setSession({ ...other, user: { ...other.user, id: 'other-user' } });
    });
    await settle();
    expect(first.stopCalls).toBe(1);
    expect(fakeSignalR.connections).toHaveLength(2);
    expect(fakeSignalR.active()).toEqual([fakeSignalR.connections[1]]);
  });

  it('unmount → stop kết nối', async () => {
    useAuthStore.getState().setSession(fakeSession('tok-1'));
    const { unmount } = renderRealtime();
    await settle();
    unmount();
    expect(onlyConnection().stopCalls).toBe(1);
  });

  it('start lần đầu thất bại (API chưa lên) → thử lại sau 2s', async () => {
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] });
    fakeSignalR.startError = new Error('negotiate 503');
    useAuthStore.getState().setSession(fakeSession('tok-1'));
    renderRealtime();
    await settle();
    const connection = onlyConnection();
    expect(connection.startCalls).toBe(1);

    fakeSignalR.startError = null;
    await act(async () => {
      await vi.advanceTimersByTimeAsync(2_000);
    });
    expect(connection.startCalls).toBe(2);
    expect(fakeSignalR.active()).toEqual([connection]);
  });
});

describe('sự kiện OrderStatusChanged', () => {
  async function connectedCustomer() {
    useAuthStore.getState().setSession(fakeSession('tok-1'));
    const rendered = renderRealtime();
    await settle();
    return { ...rendered, connection: onlyConnection() };
  }

  it('payload đúng → toast nhãn trạng thái tiếng Việt + invalidate qk.myOrders', async () => {
    const { queryClient, connection } = await connectedCustomer();
    seedDetail(queryClient, 'New');
    queryClient.setQueryData(['my-orders', 'list', { page: 1 }], { items: [] });

    act(() => {
      connection.emit(ORDER_STATUS_CHANGED, event('Confirmed'));
    });

    expect(await screen.findByText('Đơn hàng #2E3F4A5B: Đã xác nhận')).toBeInTheDocument();
    expect(isDetailInvalidated(queryClient)).toBe(true);
    expect(queryClient.getQueryState(['my-orders', 'list', { page: 1 }])?.isInvalidated).toBe(true);
  });

  it.each([
    ['null', null],
    ['chuỗi', 'Confirmed'],
    ['thiếu status', { orderId: ORDER_ID, occurredAt: OCCURRED_AT }],
    ['status lạ', { orderId: ORDER_ID, status: 'Shipped', occurredAt: OCCURRED_AT }],
    ['status sai hoa thường', { orderId: ORDER_ID, status: 'confirmed', occurredAt: OCCURRED_AT }],
    ['orderId không phải guid', { orderId: '42', status: 'Confirmed', occurredAt: OCCURRED_AT }],
    [
      'occurredAt không phải ngày',
      { orderId: ORDER_ID, status: 'Confirmed', occurredAt: 'hôm qua' },
    ],
  ])('payload sai (%s) → bỏ qua: không toast, không invalidate, không lỗi', async (_, payload) => {
    vi.spyOn(console, 'warn').mockImplementation(() => undefined);
    const info = vi.spyOn(toast, 'info');
    const { queryClient, connection } = await connectedCustomer();
    seedDetail(queryClient, 'New');

    expect(() => {
      connection.emit(ORDER_STATUS_CHANGED, payload);
    }).not.toThrow();

    expect(info).not.toHaveBeenCalled();
    expect(isDetailInvalidated(queryClient)).toBe(false);
  });

  it('occurredAt dạng DateTimeOffset của .NET (+00:00, 7 chữ số lẻ) vẫn hợp lệ', async () => {
    const { queryClient, connection } = await connectedCustomer();
    seedDetail(queryClient, 'Confirmed');

    act(() => {
      connection.emit(ORDER_STATUS_CHANGED, {
        orderId: ORDER_ID,
        status: 'Completed',
        occurredAt: '2026-11-22T03:15:00.1234567+00:00',
      });
    });

    expect(await screen.findByText('Đơn hàng #2E3F4A5B: Hoàn thành')).toBeInTheDocument();
    expect(isDetailInvalidated(queryClient)).toBe(true);
  });

  it('chính khách vừa huỷ ở tab này (cache đã Cancelled) → không toast trùng, vẫn invalidate', async () => {
    const info = vi.spyOn(toast, 'info');
    const { queryClient, connection } = await connectedCustomer();
    seedDetail(queryClient, 'Cancelled');

    act(() => {
      connection.emit(ORDER_STATUS_CHANGED, event('Cancelled'));
    });

    expect(info).not.toHaveBeenCalled();
    expect(isDetailInvalidated(queryClient)).toBe(true);
  });

  it('kết nối lại sau khi rớt mạng → invalidate qk.myOrders (có thể đã lỡ sự kiện)', async () => {
    const { queryClient, connection } = await connectedCustomer();
    seedDetail(queryClient, 'New');

    act(() => {
      connection.simulateReconnected();
    });

    expect(isDetailInvalidated(queryClient)).toBe(true);
  });
});

describe('toàn app (AppProviders thật)', () => {
  it('khách đang xem Lịch sử đơn, admin xác nhận đơn → toast và danh sách tự đổi sang "Đã xác nhận"', async () => {
    let status: OrderStatus = 'New';
    server.use(
      ...cartApi([]).handlers,
      http.get('/api/v1/orders/mine', () => {
        const body: PagedResultOfMyOrderSummaryDto = {
          items: [
            {
              id: ORDER_ID,
              status,
              total: 250000,
              itemCount: 1,
              createdAt: '2026-11-22T03:00:00Z',
            },
          ],
          page: 1,
          pageSize: 10,
          totalCount: 1,
          totalPages: 1,
        };
        return HttpResponse.json(body);
      }),
    );
    useAuthStore.getState().setSession(fakeSession('tok-1'));
    renderApp(routes, '/orders');

    const list = await screen.findByRole('list', { name: 'Danh sách đơn hàng' });
    expect(within(list).getByRole('listitem')).toHaveTextContent('Mới');
    await settle();
    const connection = onlyConnection();

    // Admin xác nhận đơn → server lưu DB rồi đẩy sự kiện tới chủ đơn.
    status = 'Confirmed';
    act(() => {
      connection.emit(ORDER_STATUS_CHANGED, event('Confirmed'));
    });

    expect(await screen.findByText('Đơn hàng #2E3F4A5B: Đã xác nhận')).toBeInTheDocument();
    expect(await within(list).findByText('Đã xác nhận')).toBeInTheDocument();

    // Đăng xuất → kết nối đóng.
    act(() => {
      useAuthStore.getState().clear();
    });
    expect(connection.stopCalls).toBe(1);
  });
});
