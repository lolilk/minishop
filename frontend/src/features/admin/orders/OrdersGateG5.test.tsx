import { act, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse, type HttpHandler } from 'msw';
import { toast } from 'sonner';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { routes } from '@/app/routes';
import type { AdminOrderDetailDto } from '@/shared/api/generated/model';
import { useAuthStore } from '@/shared/auth';
import { fakeAdminSession, fakeSession, resetAuthStore } from '@/test/auth';
import {
  ADMIN_ORDER_URL,
  adminOrder,
  adminOrderId,
  adminOrderPath,
  adminOrdersApi,
} from '@/test/msw/admin-orders';
import { server } from '@/test/msw/server';
import { renderRoutes } from '@/test/render';

/**
 * Cổng G5 (tester) — các nhánh màn 11 mà OrdersPage.test.tsx chưa phủ: chặn quyền trên đúng route đơn hàng,
 * nút Back/Forward của trình duyệt với bộ lọc trên URL, lỗi khác 409 khi chuyển trạng thái (500/404), chống
 * bấm đúp khi request đang chạy, và nút đi theo cờ `can*` của server (không tự suy từ trạng thái).
 */

function setup(path: string, seed?: AdminOrderDetailDto[], overrides: HttpHandler[] = []) {
  const api = adminOrdersApi(seed);
  server.use(...api.handlers);
  server.use(...overrides);
  const user = userEvent.setup();
  return { api, user, ...renderRoutes(routes, path, { toaster: true }) };
}

function statusRegion() {
  return within(screen.getByRole('region', { name: 'Xử lý đơn' }));
}

beforeEach(() => {
  resetAuthStore();
  useAuthStore.getState().setSession(fakeAdminSession('token-admin'));
});

afterEach(() => {
  resetAuthStore();
  toast.dismiss();
});

describe('Cổng G5 — màn 11: quyền truy cập', () => {
  it.each([['/admin/orders'], [`/admin/orders/${adminOrderId(1)}`]])(
    'Customer mở %s → trang 403, không gọi API admin đơn hàng',
    async (path) => {
      useAuthStore.getState().setSession(fakeSession('token-customer'));
      const { api } = setup(path);

      expect(
        await screen.findByRole('heading', { name: 'Bạn không có quyền truy cập trang này' }),
      ).toBeInTheDocument();
      expect(screen.queryByRole('table')).toBeNull();
      expect(screen.queryByRole('region', { name: 'Xử lý đơn' })).toBeNull();
      expect(api.requests).toHaveLength(0);
    },
  );
});

describe('Cổng G5 — màn 11: bộ lọc trên URL', () => {
  it('Back/Forward của trình duyệt khôi phục bộ lọc và bảng tương ứng', async () => {
    const seed = [
      adminOrder(1, 'New'),
      adminOrder(2, 'Confirmed'),
      adminOrder(3, 'Completed'),
      adminOrder(4, 'Cancelled'),
    ];
    const { user, router } = setup('/admin/orders', seed);
    await waitFor(() => {
      expect(screen.getByRole('status')).toHaveTextContent('4 đơn hàng');
    });

    await user.selectOptions(screen.getByLabelText('Trạng thái'), 'Completed');
    await waitFor(() => {
      expect(screen.getByRole('status')).toHaveTextContent('1 đơn ở trạng thái “Hoàn thành”');
    });

    await act(() => router.navigate(-1));
    await waitFor(() => {
      expect(router.state.location.search).toBe('');
    });
    expect(screen.getByLabelText('Trạng thái')).toHaveValue('');
    await waitFor(() => {
      expect(screen.getByRole('status')).toHaveTextContent('4 đơn hàng');
    });

    await act(() => router.navigate(1));
    await waitFor(() => {
      expect(router.state.location.search).toBe('?status=Completed');
    });
    expect(screen.getByLabelText('Trạng thái')).toHaveValue('Completed');
    await waitFor(() => {
      expect(screen.getByRole('status')).toHaveTextContent('1 đơn ở trạng thái “Hoàn thành”');
    });
  });
});

describe('Cổng G5 — màn 11: chuyển trạng thái, các nhánh lỗi khác 409', () => {
  it('500 → toast lỗi chung, không tải lại, trạng thái và nút giữ nguyên để thử lại', async () => {
    const { api, user } = setup(`/admin/orders/${adminOrderId(1)}`, undefined, [
      http.post(`${ADMIN_ORDER_URL}/confirm`, () => new HttpResponse(null, { status: 500 })),
    ]);
    await user.click(await screen.findByRole('button', { name: 'Xác nhận đơn' }));

    expect(
      await screen.findByText('Không cập nhật được đơn hàng, vui lòng thử lại.'),
    ).toBeInTheDocument();
    expect(
      statusRegion().getByText('Mới', { selector: '[data-slot="order-status-badge"]' }),
    ).toBeInTheDocument();
    expect(statusRegion().getByRole('button', { name: 'Xác nhận đơn' })).toBeEnabled();
    expect(statusRegion().getByRole('button', { name: 'Huỷ đơn' })).toBeEnabled();
    expect(api.find('GET', adminOrderPath(adminOrderId(1)))).toHaveLength(1);
  });

  it('404 (đơn vừa bị xoá) → toast "không còn tồn tại" rồi tải lại → "Không tìm thấy đơn hàng."', async () => {
    const { api, user } = setup(`/admin/orders/${adminOrderId(1)}`);
    await screen.findByRole('button', { name: 'Xác nhận đơn' });
    api.orders.splice(0, api.orders.length); // server không còn đơn này

    await user.click(screen.getByRole('button', { name: 'Xác nhận đơn' }));

    expect(await screen.findByText('Đơn hàng không còn tồn tại.')).toBeInTheDocument();
    expect(await screen.findByText('Không tìm thấy đơn hàng.')).toBeInTheDocument();
    expect(api.find('POST', `${adminOrderPath(adminOrderId(1))}/confirm`)).toHaveLength(1);
  });
});

describe('Cổng G5 — màn 11: nút hành động', () => {
  it('đang gửi xác nhận → mọi nút bị khoá, bấm thêm không gửi request thứ hai', async () => {
    let release: () => void = () => undefined;
    const gate = new Promise<void>((resolve) => {
      release = resolve;
    });
    const { api, user } = setup(`/admin/orders/${adminOrderId(1)}`);
    server.use(
      http.post(`${ADMIN_ORDER_URL}/confirm`, async () => {
        await gate;
        return undefined; // rơi xuống handler có trạng thái của adminOrdersApi
      }),
    );

    await user.click(await screen.findByRole('button', { name: 'Xác nhận đơn' }));
    const pendingButton = await screen.findByRole('button', { name: 'Đang xác nhận…' });
    expect(pendingButton).toBeDisabled();
    expect(statusRegion().getByRole('button', { name: 'Huỷ đơn' })).toBeDisabled();
    await user.click(pendingButton);

    release();
    expect(await screen.findByText('Đã xác nhận đơn #00000001.')).toBeInTheDocument();
    expect(api.find('POST', `${adminOrderPath(adminOrderId(1))}/confirm`)).toHaveLength(1);
  });

  it('nút đi theo cờ can* của server, không tự suy từ trạng thái', async () => {
    // Server nói đơn "Mới" nhưng chỉ cho huỷ (vd. quy tắc tương lai) → FE không được tự hiện "Xác nhận đơn".
    const order = {
      ...adminOrder(1, 'New'),
      canConfirm: false,
      canComplete: false,
      canCancel: true,
    };
    setup(`/admin/orders/${adminOrderId(1)}`, undefined, [
      http.get(ADMIN_ORDER_URL, () => HttpResponse.json(order)),
    ]);

    await screen.findByRole('region', { name: 'Xử lý đơn' });
    expect(statusRegion().getByRole('button', { name: 'Huỷ đơn' })).toBeInTheDocument();
    expect(statusRegion().queryByRole('button', { name: 'Xác nhận đơn' })).toBeNull();
    expect(statusRegion().queryByRole('button', { name: 'Đánh dấu hoàn thành' })).toBeNull();
  });
});
