import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse, type HttpHandler } from 'msw';
import { toast } from 'sonner';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { routes } from '@/app/routes';
import type { AdminOrderDetailDto } from '@/shared/api/generated/model';
import { useAuthStore } from '@/shared/auth';
import { qk } from '@/shared/lib/query-keys';
import { fakeAdminSession, resetAuthStore } from '@/test/auth';
import {
  ADMIN_ORDER_URL,
  ADMIN_ORDERS_URL,
  adminOrder,
  adminOrderId,
  adminOrderPath,
  adminOrdersApi,
} from '@/test/msw/admin-orders';
import { server } from '@/test/msw/server';
import { renderRoutes } from '@/test/render';

function setup(path: string, seed?: AdminOrderDetailDto[], overrides: HttpHandler[] = []) {
  const api = adminOrdersApi(seed);
  server.use(...api.handlers);
  server.use(...overrides);
  const user = userEvent.setup();
  return { api, user, ...renderRoutes(routes, path, { toaster: true }) };
}

/** 4 đơn ở 4 trạng thái (đơn 4 mới nhất). */
function mixedOrders() {
  return [
    adminOrder(1, 'New'),
    adminOrder(2, 'Confirmed'),
    adminOrder(3, 'Completed'),
    adminOrder(4, 'Cancelled'),
  ];
}

async function findTable() {
  return screen.findByRole('table', { name: 'Danh sách đơn hàng quản trị' });
}

function bodyRows(table: HTMLElement) {
  return within(table).getAllByRole('row').slice(1);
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

describe('Màn 11 — Admin đơn hàng: danh sách', () => {
  it('skeleton → bảng mới nhất trước: mã đơn, khách, tổng VND, badge; mục "Đơn hàng" trong menu admin', async () => {
    const { api } = setup('/admin/orders', mixedOrders());

    expect(await screen.findByTestId('table-skeleton')).toBeInTheDocument();
    const table = await findTable();

    expect(screen.getByRole('status')).toHaveTextContent('4 đơn hàng');
    const rows = bodyRows(table);
    expect(rows).toHaveLength(4);
    const first = within(rows[0] ?? table);
    expect(first.getByText('#00000004')).toBeInTheDocument();
    expect(first.getByText('Khách 4')).toBeInTheDocument();
    expect(first.getByText('khach4@minishop.local')).toBeInTheDocument();
    expect(first.getByText('1.250.000 ₫')).toBeInTheDocument();
    expect(first.getByText('Đã huỷ')).toBeInTheDocument();
    expect(
      within(rows[3] ?? table).getByRole('link', { name: 'Xử lý đơn #00000001' }),
    ).toHaveAttribute('href', `/admin/orders/${adminOrderId(1)}`);
    expect(api.find('GET', ADMIN_ORDERS_URL)[0]?.search).toBe('?page=1&pageSize=20');

    const nav = screen.getByRole('navigation', { name: 'Quản trị' });
    expect(within(nav).getByRole('link', { name: 'Đơn hàng' })).toHaveAttribute(
      'aria-current',
      'page',
    );
  });

  it('tên link mỗi dòng chứa chữ hiển thị (WCAG 2.5.3): "Xử lý đơn #…" khi còn thao tác, "Xem đơn #…" khi đã kết thúc', async () => {
    setup('/admin/orders', mixedOrders());
    const table = await findTable();
    const rows = bodyRows(table);

    const newLink = within(rows[3] ?? table).getByRole('link', { name: 'Xử lý đơn #00000001' });
    expect(newLink).toHaveTextContent(/^Xử lý/);
    const completedLink = within(rows[1] ?? table).getByRole('link', {
      name: 'Xem đơn #00000003',
    });
    expect(completedLink).toHaveTextContent(/^Xem/);
    expect(completedLink).not.toHaveAttribute('aria-label');
  });

  it('lọc trạng thái đồng bộ URL (?status=), về trang 1; F5 giữ bộ lọc; giá trị lạ coi như "Tất cả"', async () => {
    const { api, user, router } = setup('/admin/orders?page=2', mixedOrders());
    await screen.findByRole('status');
    await waitFor(() => {
      expect(screen.getByRole('status')).toHaveTextContent('4 đơn hàng');
    });

    await user.selectOptions(screen.getByLabelText('Trạng thái'), 'Confirmed');

    await waitFor(() => {
      expect(router.state.location.search).toBe('?status=Confirmed');
    });
    await waitFor(() => {
      expect(screen.getByRole('status')).toHaveTextContent('1 đơn ở trạng thái “Đã xác nhận”');
    });
    expect(bodyRows(await findTable())).toHaveLength(1);
    expect(api.find('GET', ADMIN_ORDERS_URL).at(-1)?.search).toBe(
      '?status=Confirmed&page=1&pageSize=20',
    );

    await user.selectOptions(screen.getByLabelText('Trạng thái'), '');
    await waitFor(() => {
      expect(router.state.location.search).toBe('');
    });
  });

  it('URL có sẵn ?status=Cancelled → ô lọc chọn sẵn; ?status=new (sai hoa thường) → không gửi status', async () => {
    const { api } = setup('/admin/orders?status=Cancelled', mixedOrders());
    await waitFor(() => {
      expect(screen.getByRole('status')).toHaveTextContent('1 đơn ở trạng thái “Đã huỷ”');
    });
    expect(screen.getByLabelText('Trạng thái')).toHaveValue('Cancelled');
    expect(api.find('GET', ADMIN_ORDERS_URL)[0]?.search).toBe(
      '?status=Cancelled&page=1&pageSize=20',
    );
  });

  it('giá trị status lạ trên URL không gây request 400', async () => {
    const { api } = setup('/admin/orders?status=new', mixedOrders());
    await findTable();
    expect(screen.getByLabelText('Trạng thái')).toHaveValue('');
    expect(api.find('GET', ADMIN_ORDERS_URL)[0]?.search).toBe('?page=1&pageSize=20');
  });

  it('phân trang giữ bộ lọc: ?status=New → Trang 2 = ?status=New&page=2', async () => {
    const seed = Array.from({ length: 25 }, (_, i) => adminOrder(i + 1, 'New'));
    seed.push(adminOrder(99, 'Completed'));
    const { api, user, router } = setup('/admin/orders?status=New', seed);
    const table = await findTable();
    expect(bodyRows(table)).toHaveLength(20);

    const pager = screen.getByRole('navigation', { name: 'Phân trang đơn hàng quản trị' });
    await user.click(within(pager).getByRole('link', { name: 'Trang 2' }));

    await waitFor(() => {
      expect(router.state.location.search).toBe('?status=New&page=2');
    });
    await waitFor(() => {
      expect(bodyRows(screen.getByRole('table'))).toHaveLength(5);
    });
    expect(api.find('GET', ADMIN_ORDERS_URL).at(-1)?.search).toBe('?status=New&page=2&pageSize=20');
    expect(
      within(screen.getByRole('navigation', { name: 'Phân trang đơn hàng quản trị' })).getByRole(
        'link',
        { name: 'Trang 2' },
      ),
    ).toHaveAttribute('aria-current', 'page');
  });

  it('rỗng theo bộ lọc → "Xem tất cả đơn" xoá bộ lọc; chưa có đơn → thông điệp rỗng', async () => {
    const { user, router } = setup('/admin/orders?status=Completed', [adminOrder(1, 'New')]);
    expect(
      await screen.findByText('Không có đơn nào ở trạng thái “Hoàn thành”'),
    ).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Xem tất cả đơn' }));
    await waitFor(() => {
      expect(router.state.location.search).toBe('');
    });
    expect(bodyRows(await findTable())).toHaveLength(1);
  });

  it('chưa có đơn nào → EmptyPanel', async () => {
    setup('/admin/orders', []);
    expect(await screen.findByText('Chưa có đơn hàng nào')).toBeInTheDocument();
  });

  it('lỗi tải danh sách → ErrorPanel → Thử lại tải được', async () => {
    let fail = true;
    const { user } = setup('/admin/orders', mixedOrders(), [
      http.get(ADMIN_ORDERS_URL, () => {
        if (fail) return new HttpResponse(null, { status: 500 });
        return undefined;
      }),
    ]);

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Không tải được danh sách đơn hàng.',
    );
    fail = false;
    await user.click(screen.getByRole('button', { name: 'Thử lại' }));
    expect(bodyRows(await findTable())).toHaveLength(4);
  });
});

describe('Màn 11 — Admin đơn hàng: chi tiết và chuyển trạng thái', () => {
  it('hiện thông tin khách, người nhận, dòng hàng giá snapshot và tổng', async () => {
    setup(`/admin/orders/${adminOrderId(1)}`);

    expect(await screen.findByTestId('order-skeleton')).toBeInTheDocument();
    expect(
      await screen.findByRole('heading', { level: 1, name: 'Đơn hàng #00000001' }),
    ).toBeInTheDocument();
    const customer = within(screen.getByRole('region', { name: 'Khách hàng và giao hàng' }));
    expect(customer.getByText('Khách 1')).toBeInTheDocument();
    expect(customer.getByText('khach1@minishop.local')).toBeInTheDocument();
    expect(customer.getByText('Nguyễn Văn A')).toBeInTheDocument();
    expect(customer.getByText('0901234567')).toBeInTheDocument();
    expect(customer.getByText('12 Lê Lợi, Q1')).toBeInTheDocument();

    const items = within(screen.getByRole('region', { name: 'Sản phẩm' }));
    expect(
      items.getByRole('row', { name: /^Áo thun\s+250\.000\s₫\s+3\s+750\.000\s₫$/ }),
    ).toBeInTheDocument();
    expect(items.getByRole('row', { name: /^Tổng cộng\s+1\.250\.000\s₫$/ })).toBeInTheDocument();
  });

  it.each([
    ['New', ['Xác nhận đơn', 'Huỷ đơn'], ['Đánh dấu hoàn thành']],
    ['Confirmed', ['Đánh dấu hoàn thành'], ['Xác nhận đơn', 'Huỷ đơn']],
    ['Completed', [], ['Xác nhận đơn', 'Đánh dấu hoàn thành', 'Huỷ đơn']],
    ['Cancelled', [], ['Xác nhận đơn', 'Đánh dấu hoàn thành', 'Huỷ đơn']],
  ] as const)('trạng thái %s → chỉ hiện nút hợp lệ', async (status, shown, hidden) => {
    setup(`/admin/orders/${adminOrderId(1)}`, [adminOrder(1, status)]);
    await screen.findByRole('region', { name: 'Xử lý đơn' });
    const region = statusRegion();
    for (const name of shown) expect(region.getByRole('button', { name })).toBeInTheDocument();
    for (const name of hidden) expect(region.queryByRole('button', { name })).toBeNull();
    if (shown.length === 0) {
      expect(region.getByText('Đơn đã kết thúc, không còn thao tác nào.')).toBeInTheDocument();
    }
  });

  it('xử lý trọn New → Confirmed → Completed từ bảng; "Về danh sách" giữ bộ lọc và bảng đã làm mới', async () => {
    const { api, user, router, queryClient } = setup('/admin/orders?status=New', mixedOrders());
    const table = await findTable();
    const listKey = qk.admin.orders.list({ status: 'New', page: 1, pageSize: 20 });
    expect(queryClient.getQueryState(listKey)?.isInvalidated).toBe(false);
    await user.click(within(table).getByRole('link', { name: 'Xử lý đơn #00000001' }));

    await user.click(await screen.findByRole('button', { name: 'Xác nhận đơn' }));
    expect(await screen.findByText('Đã xác nhận đơn #00000001.')).toBeInTheDocument();
    expect(
      statusRegion().getByText('Đã xác nhận', { selector: '[data-slot="order-status-badge"]' }),
    ).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Xử lý đơn' })).toHaveFocus();
    // Bảng (đang không hiển thị) bị đánh dấu cũ → quay lại sẽ tải lại dù app có staleTime 30s.
    expect(queryClient.getQueryState(listKey)?.isInvalidated).toBe(true);

    await user.click(statusRegion().getByRole('button', { name: 'Đánh dấu hoàn thành' }));
    expect(await screen.findByText('Đã hoàn thành đơn #00000001.')).toBeInTheDocument();
    expect(
      statusRegion().getByText('Hoàn thành', { selector: '[data-slot="order-status-badge"]' }),
    ).toBeInTheDocument();
    expect(statusRegion().queryByRole('button')).toBeNull();

    expect(api.find('POST', `${adminOrderPath(adminOrderId(1))}/confirm`)).toHaveLength(1);
    expect(api.find('POST', `${adminOrderPath(adminOrderId(1))}/complete`)).toHaveLength(1);

    await user.click(screen.getByRole('link', { name: 'Về danh sách đơn hàng' }));
    await waitFor(() => {
      expect(router.state.location.search).toBe('?status=New');
    });
    // Danh sách đã bị invalidate → tải lại: đơn rời khỏi bộ lọc "Mới".
    expect(await screen.findByText('Không có đơn nào ở trạng thái “Mới”')).toBeInTheDocument();
  });

  it('huỷ đơn New có hộp xác nhận: "Không" không gửi request; "Xác nhận huỷ" → Đã huỷ', async () => {
    const { api, user } = setup(`/admin/orders/${adminOrderId(1)}`);
    const cancelPath = `${adminOrderPath(adminOrderId(1))}/cancel`;

    await user.click(await screen.findByRole('button', { name: 'Huỷ đơn' }));
    let dialog = await screen.findByRole('alertdialog', { name: 'Huỷ đơn hàng này?' });
    expect(dialog).toHaveTextContent('Đơn #00000001 của Khách 1');
    await user.click(within(dialog).getByRole('button', { name: 'Không' }));
    await waitFor(() => {
      expect(screen.queryByRole('alertdialog')).toBeNull();
    });
    expect(api.find('POST', cancelPath)).toHaveLength(0);

    await user.click(screen.getByRole('button', { name: 'Huỷ đơn' }));
    dialog = await screen.findByRole('alertdialog', { name: 'Huỷ đơn hàng này?' });
    await user.click(within(dialog).getByRole('button', { name: 'Xác nhận huỷ' }));

    expect(await screen.findByText('Đã huỷ đơn #00000001.')).toBeInTheDocument();
    await waitFor(() => {
      expect(screen.queryByRole('alertdialog')).toBeNull();
    });
    expect(
      statusRegion().getByText('Đã huỷ', { selector: '[data-slot="order-status-badge"]' }),
    ).toBeInTheDocument();
    expect(statusRegion().queryByRole('button')).toBeNull();
    expect(api.find('POST', cancelPath)).toHaveLength(1);
    await waitFor(() => {
      expect(screen.getByRole('heading', { name: 'Xử lý đơn' })).toHaveFocus();
    });
  });

  it('409 sai luồng (admin khác vừa huỷ) → toast detail của server rồi tải lại đơn', async () => {
    const { api, user } = setup(`/admin/orders/${adminOrderId(1)}`);
    await screen.findByRole('button', { name: 'Xác nhận đơn' });
    api.setStatus(adminOrderId(1), 'Cancelled');
    const detailGets = api.find('GET', adminOrderPath(adminOrderId(1))).length;

    await user.click(screen.getByRole('button', { name: 'Xác nhận đơn' }));

    expect(
      await screen.findByText('Không thể xác nhận đơn đang ở trạng thái Đã huỷ.'),
    ).toBeInTheDocument();
    await waitFor(() => {
      expect(
        statusRegion().getByText('Đã huỷ', { selector: '[data-slot="order-status-badge"]' }),
      ).toBeInTheDocument();
    });
    expect(statusRegion().queryByRole('button')).toBeNull();
    expect(api.find('GET', adminOrderPath(adminOrderId(1))).length).toBeGreaterThan(detailGets);
  });

  it('409 concurrency_conflict (không có detail) → toast title rồi tải lại', async () => {
    const { api, user } = setup(`/admin/orders/${adminOrderId(1)}`, undefined, [
      http.post(`${ADMIN_ORDER_URL}/confirm`, () =>
        HttpResponse.json(
          {
            status: 409,
            title: 'Dữ liệu đã bị người khác thay đổi, vui lòng tải lại',
            code: 'concurrency_conflict',
          },
          { status: 409 },
        ),
      ),
    ]);
    await user.click(await screen.findByRole('button', { name: 'Xác nhận đơn' }));
    expect(
      await screen.findByText('Dữ liệu đã bị người khác thay đổi, vui lòng tải lại'),
    ).toBeInTheDocument();
    await waitFor(() => {
      expect(api.find('GET', adminOrderPath(adminOrderId(1))).length).toBeGreaterThan(1);
    });
  });

  it('lỗi tải chi tiết → Thử lại; mã đơn không tồn tại → "Không tìm thấy" + về danh sách', async () => {
    let fail = true;
    const { user } = setup(`/admin/orders/${adminOrderId(1)}`, undefined, [
      http.get(ADMIN_ORDER_URL, () => {
        if (fail) return HttpResponse.error();
        return undefined;
      }),
    ]);
    expect(await screen.findByRole('alert')).toHaveTextContent('Không tải được đơn hàng.');
    fail = false;
    await user.click(screen.getByRole('button', { name: 'Thử lại' }));
    expect(await screen.findByRole('button', { name: 'Xác nhận đơn' })).toBeInTheDocument();
  });

  it('đơn không tồn tại → "Không tìm thấy đơn hàng."', async () => {
    setup(`/admin/orders/${adminOrderId(42)}`);
    expect(await screen.findByText('Không tìm thấy đơn hàng.')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Về danh sách đơn hàng' })).toHaveAttribute(
      'href',
      '/admin/orders',
    );
  });
});
