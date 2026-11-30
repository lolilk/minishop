import { act, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse, type HttpHandler } from 'msw';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { routes } from '@/app/routes';
import type { DailyOrderStatsItemDto } from '@/shared/api/generated/model';
import { useAuthStore } from '@/shared/auth';
import { useI18nStore } from '@/shared/i18n';
import { fakeAdminSession, resetAuthStore } from '@/test/auth';
import { ADMIN_STATS_URL, adminStatsApi, statsDay } from '@/test/msw/admin-stats';
import { server } from '@/test/msw/server';
import { renderRoutes } from '@/test/render';

/** Intl dùng khoảng trắng không ngắt trước ₫ — chuẩn hoá để so sánh. */
const normalize = (s: string | null) => (s ?? '').replace(/\s/gu, ' ');

// "Hôm nay" cố định: 10:00 giờ Việt Nam ngày 26/11/2026 → 30 ngày gần nhất = 28/10 … 26/11.
const NOW = new Date('2026-11-26T03:00:00Z');

/** 3 ngày có đơn trong 30 ngày gần nhất; tổng 6 đơn (1 huỷ), doanh thu 1.250.000 ₫. */
const SAMPLE: DailyOrderStatsItemDto[] = [
  statsDay('2026-11-01', { newCount: 1, revenue: 100_000 }),
  statsDay('2026-11-02', {
    confirmedCount: 1,
    completedCount: 1,
    cancelledCount: 1,
    revenue: 350_000,
  }),
  statsDay('2026-11-26', { newCount: 2, revenue: 800_000 }),
];

function setup(path = '/admin/stats', known = SAMPLE, overrides: HttpHandler[] = []) {
  const api = adminStatsApi(known);
  // Handler đứng trước trong cùng một lần `use` được ưu tiên → override trước, giả lập sau.
  server.use(...overrides, api.handler);
  const user = userEvent.setup();
  return { api, user, ...renderRoutes(routes, path) };
}

function chart() {
  return screen.findByRole('group', { name: 'Số đơn và doanh thu theo ngày' });
}

beforeEach(() => {
  // Chỉ giả `Date` (không giả setTimeout) — userEvent và MSW vẫn chạy bình thường.
  vi.useFakeTimers({ toFake: ['Date'] });
  vi.setSystemTime(NOW);
  resetAuthStore();
  useAuthStore.getState().setSession(fakeAdminSession('token-admin'));
});

afterEach(() => {
  vi.useRealTimers();
  resetAuthStore();
});

describe('Admin — thống kê đơn theo ngày (N10)', () => {
  it('skeleton → thẻ tổng + biểu đồ đủ 30 ngày; mặc định gửi 30 ngày gần nhất theo giờ shop', async () => {
    const { api } = setup();

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Thống kê đơn hàng' }),
    ).toBeVisible();
    expect(screen.getByTestId('stats-skeleton')).toBeInTheDocument();
    const group = await chart();

    expect(api.requests).toEqual([{ from: '2026-10-28', to: '2026-11-26' }]);
    expect(screen.getByRole('status')).toHaveTextContent('Từ 28/10/2026 đến 26/11/2026 (30 ngày)');
    const totals = within(screen.getByRole('list', { name: 'Tổng trong khoảng' }));
    expect(totals.getByText('Tổng số đơn').parentElement).toHaveTextContent('6');
    expect(normalize(totals.getByText('Doanh thu').parentElement?.textContent ?? '')).toContain(
      '1.250.000 ₫',
    );
    expect(totals.getByText('Đơn đã huỷ').parentElement).toHaveTextContent('1');

    // Mỗi ngày một mục có nhãn đầy đủ; ngày lịch không lệch múi giờ (02/11 vẫn là 02/11).
    const points = within(group).getAllByRole('listitem');
    expect(points).toHaveLength(30);
    expect(
      within(group).getByRole('listitem', {
        name: (name) => normalize(name) === 'Thứ 2, 02/11/2026: 3 đơn, doanh thu 350.000 ₫',
      }),
    ).toBeInTheDocument();
    expect(group).toHaveAccessibleDescription(/Nhiều đơn nhất: 3 đơn vào Thứ 2, 02\/11\/2026/);
    expect(document.title).toBe('Thống kê đơn hàng · MiniShop');
  });

  it('preset 7 ngày → gửi from/to mới, URL ?range=7, nút được nhấn', async () => {
    const { api, user, router } = setup();
    await chart();

    const presets = within(screen.getByRole('group', { name: 'Khoảng nhanh' }));
    expect(presets.getByRole('button', { name: '30 ngày gần nhất' })).toHaveAttribute(
      'aria-pressed',
      'true',
    );
    await user.click(presets.getByRole('button', { name: '7 ngày gần nhất' }));

    await waitFor(() => {
      expect(api.requests.at(-1)).toEqual({ from: '2026-11-20', to: '2026-11-26' });
    });
    expect(router.state.location.search).toBe('?range=7');
    expect(presets.getByRole('button', { name: '7 ngày gần nhất' })).toHaveAttribute(
      'aria-pressed',
      'true',
    );
    await waitFor(async () => {
      expect(within(await chart()).getAllByRole('listitem')).toHaveLength(7);
    });
    expect(screen.getByLabelText('Từ ngày')).toHaveValue('2026-11-20');
    expect(screen.getByLabelText('Đến ngày')).toHaveValue('2026-11-26');
  });

  it('server trả 400 cho link sửa tay → lỗi hiện dưới đúng ô ngày', async () => {
    setup('/admin/stats?from=2026-11-20&to=2026-11-01', SAMPLE, [
      http.get(ADMIN_STATS_URL, () =>
        HttpResponse.json(
          {
            status: 400,
            title: 'One or more validation errors occurred.',
            errors: { from: ['Ngày bắt đầu phải trước hoặc bằng ngày kết thúc.'] },
          },
          { status: 400 },
        ),
      ),
    ]);

    const from = await screen.findByLabelText('Từ ngày');
    await waitFor(() => {
      expect(from).toHaveAccessibleDescription('Ngày bắt đầu phải trước hoặc bằng ngày kết thúc.');
    });
    expect(from).toHaveAttribute('aria-invalid', 'true');
    expect(screen.getByLabelText('Đến ngày')).not.toHaveAttribute('aria-invalid');
    expect(screen.getByRole('alert')).toHaveTextContent('Khoảng ngày không hợp lệ');
    expect(screen.queryByRole('button', { name: 'Thử lại' })).not.toBeInTheDocument();
  });

  it('khoảng tuỳ chọn: kiểm ở client (quá 90 ngày) rồi gửi đúng from/to', async () => {
    const { api, user, router } = setup();
    await chart();
    const from = screen.getByLabelText('Từ ngày');
    const to = screen.getByLabelText('Đến ngày');

    await user.clear(from);
    await user.type(from, '2026-01-01');
    await user.click(screen.getByRole('button', { name: 'Xem' }));
    expect(await screen.findByText('Khoảng thống kê tối đa 90 ngày.')).toBeInTheDocument();
    expect(to).toHaveAttribute('aria-invalid', 'true');
    expect(api.requests).toHaveLength(1);

    await user.clear(from);
    await user.type(from, '2026-11-01');
    await user.clear(to);
    await user.type(to, '2026-11-05');
    await user.click(screen.getByRole('button', { name: 'Xem' }));

    await waitFor(() => {
      expect(api.requests.at(-1)).toEqual({ from: '2026-11-01', to: '2026-11-05' });
    });
    expect(router.state.location.search).toBe('?from=2026-11-01&to=2026-11-05');
    expect(
      within(screen.getByRole('group', { name: 'Khoảng nhanh' })).getByRole('button', {
        name: '30 ngày gần nhất',
      }),
    ).toHaveAttribute('aria-pressed', 'false');
  });

  it('khoảng toàn 0 đơn → trạng thái rỗng + nút xem 90 ngày', async () => {
    const { api, user } = setup('/admin/stats?range=7', []);

    expect(await screen.findByText('Không có đơn nào trong khoảng này.')).toBeInTheDocument();
    expect(screen.queryByRole('group', { name: 'Số đơn và doanh thu theo ngày' })).toBeNull();
    expect(screen.getByText('Tổng số đơn').parentElement).toHaveTextContent('0');

    await user.click(screen.getByRole('button', { name: 'Xem 90 ngày gần nhất' }));
    await waitFor(() => {
      expect(api.requests.at(-1)).toEqual({ from: '2026-08-29', to: '2026-11-26' });
    });
  });

  it('lỗi server (500) → thông báo + Thử lại tải lại được', async () => {
    let fail = true;
    const { user } = setup('/admin/stats', SAMPLE, [
      http.get(ADMIN_STATS_URL, () =>
        fail ? HttpResponse.json({ status: 500 }, { status: 500 }) : undefined,
      ),
    ]);

    expect(await screen.findByText('Không tải được thống kê.')).toBeInTheDocument();
    fail = false;
    await user.click(screen.getByRole('button', { name: 'Thử lại' }));
    expect(await chart()).toBeInTheDocument();
  });

  it('bàn phím: một điểm dừng Tab, mũi tên/Home/End đổi ngày, tooltip theo ngày đang focus', async () => {
    const { user } = setup('/admin/stats?range=7');
    const group = await chart();
    const points = within(group).getAllByRole('listitem');
    expect(points.filter((p) => p.getAttribute('tabindex') === '0')).toHaveLength(1);

    act(() => {
      points[0]?.focus();
    });
    expect(screen.getByTestId('chart-tooltip')).toHaveTextContent('Thứ 6, 20/11/2026');

    await user.keyboard('{End}');
    expect(points[6]).toHaveFocus();
    expect(points[6]).toHaveAttribute('tabindex', '0');
    expect(points[0]).toHaveAttribute('tabindex', '-1');
    const tooltip = screen.getByTestId('chart-tooltip');
    expect(tooltip).toHaveTextContent('Thứ 5, 26/11/2026');
    expect(normalize(tooltip.textContent)).toContain('800.000 ₫');

    await user.keyboard('{ArrowLeft}');
    expect(points[5]).toHaveFocus();
    await user.keyboard('{Home}');
    expect(points[0]).toHaveFocus();
    await user.keyboard('{ArrowLeft}'); // đã ở đầu → đứng yên
    expect(points[0]).toHaveFocus();
  });

  it('bảng số liệu tương đương (a11y): tiêu đề cột/hàng, đủ ngày, dòng tổng', async () => {
    const { user } = setup('/admin/stats?range=7');
    await chart();

    const summary = screen.getByText('Xem bảng số liệu');
    await user.click(summary);
    expect(summary.closest('details')).toHaveAttribute('open');

    const table = screen.getByRole('table', { name: 'Bảng số liệu đơn theo ngày' });
    const headers = within(table)
      .getAllByRole('columnheader')
      .map((h) => h.textContent);
    expect(headers).toEqual([
      'Ngày',
      'Số đơn',
      'Mới',
      'Đã xác nhận',
      'Hoàn thành',
      'Đã huỷ',
      'Doanh thu',
    ]);
    const rowHeaders = within(table).getAllByRole('rowheader');
    expect(rowHeaders).toHaveLength(8); // 7 ngày + Tổng
    const lastDay = within(table).getByRole('rowheader', { name: '26/11/2026' }).closest('tr');
    expect(lastDay).not.toBeNull();
    const cells = within(lastDay as HTMLElement).getAllByRole('cell');
    expect(cells.map((c) => normalize(c.textContent))).toEqual([
      '2',
      '2',
      '0',
      '0',
      '0',
      '800.000 ₫',
    ]);
  });

  it('English: chữ, ngày (MM/dd) và tiền theo locale', async () => {
    await act(() => useI18nStore.getState().setLocale('en'));
    setup('/admin/stats?range=7');

    const group = await screen.findByRole('group', { name: 'Orders and revenue per day' });
    expect(screen.getByRole('heading', { level: 1, name: 'Order statistics' })).toBeVisible();
    expect(screen.getByRole('status')).toHaveTextContent('11/20/2026 to 11/26/2026 (7 days)');
    expect(
      within(group).getByRole('listitem', {
        name: (name) => normalize(name) === 'Thu, 11/26/2026: 2 orders, revenue ₫800,000',
      }),
    ).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Last 7 days' })).toHaveAttribute(
      'aria-pressed',
      'true',
    );
    expect(screen.getByLabelText('From')).toBeInTheDocument();
    expect(screen.getByRole('table', { name: 'Daily order data table' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Statistics' })).toHaveAttribute(
      'aria-current',
      'page',
    );
  });

  it('menu admin có mục "Thống kê"', async () => {
    setup('/admin');
    const nav = await screen.findByRole('navigation', { name: 'Quản trị' });
    expect(within(nav).getByRole('link', { name: 'Thống kê' })).toHaveAttribute(
      'href',
      '/admin/stats',
    );
  });
});
