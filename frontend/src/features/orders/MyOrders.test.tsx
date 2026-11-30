import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse, type HttpHandler } from 'msw';
import { toast } from 'sonner';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { routes } from '@/app/routes';
import type {
  MyOrderDetailDto,
  MyOrderSummaryDto,
  PagedResultOfMyOrderSummaryDto,
} from '@/shared/api/generated/model';
import { useAuthStore } from '@/shared/auth';
import { fakeAdminSession, fakeSession, resetAuthStore } from '@/test/auth';
import { cartApi } from '@/test/msw/cart';
import { server } from '@/test/msw/server';
import { renderRoutes } from '@/test/render';

const MINE_URL = '/api/v1/orders/mine';
const ORDER_ID = '0193a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a5b';

function summary(i: number, status: MyOrderSummaryDto['status'] = 'New'): MyOrderSummaryDto {
  return {
    id: `0193a1b2-c3d4-7e5f-8a9b-0c1d2e3f4a${String(i).padStart(2, '0')}`,
    status,
    total: 100000 * i,
    itemCount: i,
    createdAt: '2026-11-15T05:30:00Z',
  };
}

function detail(overrides: Partial<MyOrderDetailDto> = {}): MyOrderDetailDto {
  return {
    id: ORDER_ID,
    status: 'New',
    total: 1250000,
    createdAt: '2026-11-15T05:30:00Z',
    updatedAt: null,
    shipping: { recipientName: 'Nguyễn Văn A', phone: '0901234567', address: '12 Lê Lợi, Q1' },
    items: [
      {
        productId: 'p1',
        productName: 'Áo thun',
        unitPrice: 250000,
        quantity: 3,
        lineTotal: 750000,
      },
      {
        productId: 'p2',
        productName: 'Quần jean',
        unitPrice: 500000,
        quantity: 1,
        lineTotal: 500000,
      },
    ],
    canCancel: true,
    ...overrides,
  };
}

function setup(path: string, handlers: HttpHandler[]) {
  server.use(...cartApi([]).handlers, ...handlers);
  const user = userEvent.setup();
  return { ...renderRoutes(routes, path, { toaster: true }), user };
}

beforeEach(() => {
  resetAuthStore();
  useAuthStore.getState().setSession(fakeSession('token-customer'));
});

afterEach(() => {
  resetAuthStore();
  toast.dismiss();
});

describe('Màn Lịch sử đơn', () => {
  it('hiện danh sách, badge trạng thái, ngày vi-VN, tổng VND và phân trang', async () => {
    let requestedPage: string | null = null;
    setup('/orders?page=2', [
      http.get(MINE_URL, ({ request }) => {
        requestedPage = new URL(request.url).searchParams.get('page');
        const body: PagedResultOfMyOrderSummaryDto = {
          items: [summary(1, 'New'), summary(2, 'Confirmed')],
          page: 2,
          pageSize: 10,
          totalCount: 22,
          totalPages: 3,
        };
        return HttpResponse.json(body);
      }),
    ]);

    const list = await screen.findByRole('list', { name: 'Danh sách đơn hàng' });
    expect(requestedPage).toBe('2');
    const items = within(list).getAllByRole('listitem');
    expect(items).toHaveLength(2);
    expect(items[0]).toHaveTextContent('Mới');
    expect(items[0]).toHaveTextContent('12:30 15/11/2026');
    expect(items[0]?.textContent).toMatch(/100\.000\s₫/);
    expect(items[1]).toHaveTextContent('Đã xác nhận');
    expect(within(list).getAllByRole('link')[0]).toHaveAttribute(
      'href',
      `/orders/${summary(1).id}`,
    );
    const nav = screen.getByRole('navigation', { name: 'Phân trang đơn hàng' });
    expect(within(nav).getByRole('link', { name: 'Trang 2' })).toHaveAttribute(
      'aria-current',
      'page',
    );
    expect(screen.getByRole('link', { name: 'Đơn hàng của tôi' })).toBeInTheDocument();
  });

  it('hiện mã đơn rút gọn từ phần cuối id', async () => {
    setup('/orders', [
      http.get(MINE_URL, () =>
        HttpResponse.json({
          items: [summary(1), summary(2)],
          page: 1,
          pageSize: 10,
          totalCount: 2,
          totalPages: 1,
        }),
      ),
    ]);
    const list = await screen.findByRole('list', { name: 'Danh sách đơn hàng' });
    const items = within(list).getAllByRole('listitem');
    expect(items[0]).toHaveTextContent('#2E3F4A01');
    expect(items[1]).toHaveTextContent('#2E3F4A02');
  });

  it('tài khoản quản trị → thông báo, không gọi API đơn của tôi', async () => {
    useAuthStore.getState().setSession(fakeAdminSession('token-admin'));
    let calls = 0;
    setup('/orders', [
      http.get(MINE_URL, () => {
        calls += 1;
        return HttpResponse.json({ status: 403, title: 'Forbidden' }, { status: 403 });
      }),
    ]);
    expect(
      await screen.findByText('Tài khoản quản trị không có đơn hàng cá nhân'),
    ).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Về trang quản trị' })).toHaveAttribute(
      'href',
      '/admin',
    );
    expect(screen.queryByRole('button', { name: 'Thử lại' })).not.toBeInTheDocument();
    expect(calls).toBe(0);
  });

  it('rỗng → thông điệp + link mua sắm', async () => {
    setup('/orders', [
      http.get(MINE_URL, () =>
        HttpResponse.json({ items: [], page: 1, pageSize: 10, totalCount: 0, totalPages: 0 }),
      ),
    ]);
    expect(await screen.findByText('Bạn chưa có đơn hàng nào.')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Bắt đầu mua sắm' })).toBeInTheDocument();
  });

  it('lỗi → thông báo + Thử lại tải lại được', async () => {
    let calls = 0;
    const { user } = setup('/orders', [
      http.get(MINE_URL, () => {
        calls += 1;
        if (calls === 1) return new HttpResponse(null, { status: 500 });
        return HttpResponse.json({
          items: [summary(1)],
          page: 1,
          pageSize: 10,
          totalCount: 1,
          totalPages: 1,
        });
      }),
    ]);
    await user.click(await screen.findByRole('button', { name: 'Thử lại' }));
    expect(await screen.findByRole('list', { name: 'Danh sách đơn hàng' })).toBeInTheDocument();
  });
});

describe('Màn Chi tiết đơn', () => {
  it('hiện sản phẩm, giá lúc đặt, tổng, trạng thái, địa chỉ giao', async () => {
    setup(`/orders/${ORDER_ID}`, [
      http.get(`${MINE_URL}/${ORDER_ID}`, () => HttpResponse.json(detail())),
    ]);
    const table = await screen.findByRole('table');
    expect(table).toHaveTextContent('Áo thun');
    expect(table.textContent).toMatch(/250\.000\s₫/);
    expect(table.textContent).toMatch(/750\.000\s₫/);
    expect(table.textContent).toMatch(/1\.250\.000\s₫/);
    expect(
      screen.getByText('Mới', { selector: '[data-slot="order-status-badge"]' }),
    ).toBeInTheDocument();
    expect(screen.getByText('12 Lê Lợi, Q1')).toBeInTheDocument();
    expect(screen.getByText('Nguyễn Văn A')).toBeInTheDocument();
  });

  it('đơn Confirmed không có nút Huỷ đơn', async () => {
    setup(`/orders/${ORDER_ID}`, [
      http.get(`${MINE_URL}/${ORDER_ID}`, () =>
        HttpResponse.json(detail({ status: 'Confirmed', canCancel: false })),
      ),
    ]);
    expect(
      await screen.findByText('Đã xác nhận', { selector: '[data-slot="order-status-badge"]' }),
    ).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Huỷ đơn' })).not.toBeInTheDocument();
  });

  it('huỷ đơn New qua dialog xác nhận → trạng thái Đã huỷ, nút biến mất', async () => {
    let cancelled = false;
    const { user } = setup(`/orders/${ORDER_ID}`, [
      http.get(`${MINE_URL}/${ORDER_ID}`, () =>
        HttpResponse.json(cancelled ? detail({ status: 'Cancelled', canCancel: false }) : detail()),
      ),
      http.post(`${MINE_URL}/${ORDER_ID}/cancel`, () => {
        cancelled = true;
        return HttpResponse.json(detail({ status: 'Cancelled', canCancel: false }));
      }),
    ]);
    await user.click(await screen.findByRole('button', { name: 'Huỷ đơn' }));
    const dialog = await screen.findByRole('alertdialog');
    expect(cancelled).toBe(false);
    await user.click(within(dialog).getByRole('button', { name: 'Xác nhận huỷ' }));
    expect(await screen.findByText('Đã huỷ đơn hàng.')).toBeInTheDocument();
    expect(cancelled).toBe(true);
    await waitFor(() => {
      expect(screen.queryByRole('button', { name: 'Huỷ đơn' })).not.toBeInTheDocument();
    });
    expect(
      screen.getByText('Đã huỷ', { selector: '[data-slot="order-status-badge"]' }),
    ).toBeInTheDocument();
  });

  it('dialog bấm "Không" → không gọi API', async () => {
    let called = false;
    const { user } = setup(`/orders/${ORDER_ID}`, [
      http.get(`${MINE_URL}/${ORDER_ID}`, () => HttpResponse.json(detail())),
      http.post(`${MINE_URL}/${ORDER_ID}/cancel`, () => {
        called = true;
        return HttpResponse.json(detail());
      }),
    ]);
    await user.click(await screen.findByRole('button', { name: 'Huỷ đơn' }));
    await user.click(await screen.findByRole('button', { name: 'Không' }));
    await waitFor(() => {
      expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument();
    });
    expect(called).toBe(false);
  });

  it('409 → toast + refetch, hiện trạng thái mới từ server', async () => {
    let getCalls = 0;
    const { user } = setup(`/orders/${ORDER_ID}`, [
      http.get(`${MINE_URL}/${ORDER_ID}`, () => {
        getCalls += 1;
        return HttpResponse.json(
          getCalls === 1 ? detail() : detail({ status: 'Confirmed', canCancel: false }),
        );
      }),
      http.post(`${MINE_URL}/${ORDER_ID}/cancel`, () =>
        HttpResponse.json(
          { status: 409, title: 'Không thể chuyển trạng thái', code: 'order.invalid_transition' },
          { status: 409, headers: { 'Content-Type': 'application/problem+json' } },
        ),
      ),
    ]);
    await user.click(await screen.findByRole('button', { name: 'Huỷ đơn' }));
    await user.click(
      within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Xác nhận huỷ' }),
    );
    expect(
      await screen.findByText(
        'Đơn hàng đã được cập nhật nên không thể huỷ. Thông tin đơn đã được tải lại.',
      ),
    ).toBeInTheDocument();
    expect(
      await screen.findByText('Đã xác nhận', { selector: '[data-slot="order-status-badge"]' }),
    ).toBeInTheDocument();
    expect(getCalls).toBeGreaterThanOrEqual(2);
    expect(screen.queryByRole('button', { name: 'Huỷ đơn' })).not.toBeInTheDocument();
  });

  it('tài khoản quản trị → thông báo, không gọi API chi tiết đơn', async () => {
    useAuthStore.getState().setSession(fakeAdminSession('token-admin'));
    let calls = 0;
    setup(`/orders/${ORDER_ID}`, [
      http.get(`${MINE_URL}/${ORDER_ID}`, () => {
        calls += 1;
        return HttpResponse.json({ status: 403, title: 'Forbidden' }, { status: 403 });
      }),
    ]);
    expect(
      await screen.findByText('Tài khoản quản trị không có đơn hàng cá nhân'),
    ).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Thử lại' })).not.toBeInTheDocument();
    expect(calls).toBe(0);
  });

  it('404 → không tìm thấy đơn', async () => {
    setup(`/orders/${ORDER_ID}`, [
      http.get(`${MINE_URL}/${ORDER_ID}`, () =>
        HttpResponse.json({ status: 404, title: 'Not found' }, { status: 404 }),
      ),
    ]);
    expect(await screen.findByText('Không tìm thấy đơn hàng.')).toBeInTheDocument();
  });

  it('lỗi mạng → Thử lại', async () => {
    let calls = 0;
    const { user } = setup(`/orders/${ORDER_ID}`, [
      http.get(`${MINE_URL}/${ORDER_ID}`, () => {
        calls += 1;
        return calls === 1 ? HttpResponse.error() : HttpResponse.json(detail());
      }),
    ]);
    await user.click(await screen.findByRole('button', { name: 'Thử lại' }));
    expect(await screen.findByRole('table')).toBeInTheDocument();
  });
});
