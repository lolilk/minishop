import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse, type HttpHandler } from 'msw';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { routes } from '@/app/routes';
import { useAuthStore } from '@/shared/auth';
import { fakeAdminSession, resetAuthStore } from '@/test/auth';
import {
  ADMIN_CATEGORIES_URL,
  ADMIN_CATEGORY_URL,
  ADMIN_PRODUCT_IMAGE_URL,
  ADMIN_PRODUCT_URL,
  ADMIN_PRODUCT_VISIBILITY_URL,
  ADMIN_PRODUCTS_URL,
  adminCatalogApi,
  CAT_PHU_KIEN,
  CAT_QUAN,
  P_AO_THUN,
  P_QUAN_JEAN,
} from '@/test/msw/admin-catalog';
import { server } from '@/test/msw/server';
import { renderRoutes } from '@/test/render';

/**
 * Cổng G3 — luồng lỗi MẠNG (không có response: mất kết nối, server sập) ở màn 9 và 10.
 * Test của từng màn đã phủ lỗi 4xx/5xx có body; ở đây `HttpResponse.error()` mô phỏng request không tới được server:
 * màn hình phải báo lỗi dễ hiểu, không mất dữ liệu đang nhập, không cập nhật lạc quan sai, và thử lại được.
 */

/** Handler lỗi mạng cho tới khi `heal()` được gọi; sau đó rơi xuống handler giả lập. */
function flaky(method: 'get' | 'post' | 'put' | 'delete', url: string) {
  let broken = true;
  const handler = http[method](url, () => (broken ? HttpResponse.error() : undefined));
  return {
    handler,
    heal: () => {
      broken = false;
    },
  };
}

function setup(path: string, overrides: HttpHandler[]) {
  const api = adminCatalogApi();
  server.use(...api.handlers);
  server.use(...overrides);
  const user = userEvent.setup({ applyAccept: false });
  renderRoutes(routes, path, { toaster: true });
  return { api, user };
}

function rowWith(text: string, selector?: string) {
  const row = screen.getByText(text, selector ? { selector } : {}).closest('tr');
  if (!row) throw new Error(`Không thấy dòng ${text}`);
  return within(row);
}

describe('Cổng G3 — admin danh mục: lỗi mạng', () => {
  beforeEach(() => {
    resetAuthStore();
    useAuthStore.getState().setSession(fakeAdminSession('token-admin'));
  });
  afterEach(resetAuthStore);

  it('tải danh sách lỗi mạng → thông báo + Thử lại → có bảng', async () => {
    const net = flaky('get', ADMIN_CATEGORIES_URL);
    const { user } = setup('/admin/categories', [net.handler]);

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Không tải được danh sách danh mục.');
    net.heal();
    await user.click(within(alert).getByRole('button', { name: 'Thử lại' }));

    expect(await screen.findByRole('table', { name: 'Danh sách danh mục' })).toBeInTheDocument();
  });

  it('thêm danh mục lỗi mạng → lỗi trong dialog, giữ tên đã nhập; bấm Lưu lại thì thành công', async () => {
    const net = flaky('post', ADMIN_CATEGORIES_URL);
    const { api, user } = setup('/admin/categories', [net.handler]);
    await screen.findByRole('table', { name: 'Danh sách danh mục' });

    const [addButton] = screen.getAllByRole('button', { name: 'Thêm danh mục' });
    if (!addButton) throw new Error('Thiếu nút Thêm danh mục');
    await user.click(addButton);
    const dialog = await screen.findByRole('dialog', { name: 'Thêm danh mục' });
    await user.type(within(dialog).getByLabelText('Tên danh mục'), 'Giày');
    await user.click(within(dialog).getByRole('button', { name: 'Lưu' }));

    expect(await within(dialog).findByRole('alert')).toHaveTextContent(
      'Không lưu được danh mục, vui lòng thử lại.',
    );
    expect(screen.getByRole('dialog', { name: 'Thêm danh mục' })).toBeInTheDocument();
    expect(within(dialog).getByLabelText('Tên danh mục')).toHaveValue('Giày');
    expect(api.categories.some((c) => c.name === 'Giày')).toBe(false);

    net.heal();
    await user.click(within(dialog).getByRole('button', { name: 'Lưu' }));

    expect(await screen.findByText('Đã thêm danh mục “Giày”.')).toBeInTheDocument();
    expect(await screen.findByRole('cell', { name: 'Giày' })).toBeInTheDocument();
  });

  it('xoá danh mục lỗi mạng → toast lỗi chung, dòng vẫn còn', async () => {
    const net = flaky('delete', ADMIN_CATEGORY_URL);
    const { api, user } = setup('/admin/categories', [net.handler]);
    await screen.findByRole('table', { name: 'Danh sách danh mục' });

    await user.click(screen.getByRole('button', { name: 'Xoá danh mục Phụ kiện' }));
    const confirm = await screen.findByRole('alertdialog', { name: 'Xoá danh mục?' });
    await user.click(within(confirm).getByRole('button', { name: 'Xoá danh mục' }));

    expect(
      await screen.findByText('Không xoá được danh mục, vui lòng thử lại.'),
    ).toBeInTheDocument();
    expect(screen.getByRole('cell', { name: 'Phụ kiện' })).toBeInTheDocument();
    expect(api.categories.some((c) => c.id === CAT_PHU_KIEN)).toBe(true);
  });
});

describe('Cổng G3 — admin sản phẩm: lỗi mạng', () => {
  beforeEach(() => {
    resetAuthStore();
    useAuthStore.getState().setSession(fakeAdminSession('token-admin'));
    URL.createObjectURL = vi.fn(() => 'blob:preview');
    URL.revokeObjectURL = vi.fn();
  });
  afterEach(resetAuthStore);

  it('tải danh sách lỗi mạng → thông báo + Thử lại → có bảng', async () => {
    const net = flaky('get', ADMIN_PRODUCTS_URL);
    const { user } = setup('/admin/products', [net.handler]);

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Không tải được danh sách sản phẩm.');
    net.heal();
    await user.click(within(alert).getByRole('button', { name: 'Thử lại' }));

    expect(
      await screen.findByRole('table', { name: 'Danh sách sản phẩm quản trị' }),
    ).toBeInTheDocument();
  });

  it('ẩn/hiện lỗi mạng → toast lỗi, công tắc trở về trạng thái cũ (không cập nhật lạc quan sai)', async () => {
    const net = flaky('post', ADMIN_PRODUCT_VISIBILITY_URL);
    const { api, user } = setup('/admin/products', [net.handler]);
    await screen.findByRole('table', { name: 'Danh sách sản phẩm quản trị' });

    const toggle = rowWith('Áo thun', 'span').getByRole('switch', {
      name: 'Hiện Áo thun ở trang khách',
    });
    expect(toggle).toBeChecked();
    await user.click(toggle);

    expect(
      await screen.findByText('Không đổi được trạng thái hiển thị, vui lòng thử lại.'),
    ).toBeInTheDocument();
    await waitFor(() => {
      expect(toggle).toBeEnabled();
    });
    expect(toggle).toBeChecked();
    expect(api.products.find((p) => p.id === P_AO_THUN)?.isVisible).toBe(true);
  });

  it('xoá sản phẩm lỗi mạng → toast lỗi chung, dòng vẫn còn', async () => {
    const net = flaky('delete', ADMIN_PRODUCT_URL);
    const { api, user } = setup('/admin/products', [net.handler]);
    await screen.findByRole('table', { name: 'Danh sách sản phẩm quản trị' });

    await user.click(screen.getByRole('button', { name: 'Xoá sản phẩm Quần jean' }));
    const confirm = await screen.findByRole('alertdialog', { name: 'Xoá sản phẩm?' });
    await user.click(within(confirm).getByRole('button', { name: 'Xoá sản phẩm' }));

    expect(
      await screen.findByText('Không xoá được sản phẩm, vui lòng thử lại.'),
    ).toBeInTheDocument();
    expect(screen.getByText('Quần jean', { selector: 'span' })).toBeInTheDocument();
    expect(api.products.some((p) => p.id === P_QUAN_JEAN)).toBe(true);
  });

  it('tạo sản phẩm lỗi mạng → lỗi trong dialog, giữ dữ liệu đã nhập, không tạo gì', async () => {
    const net = flaky('post', ADMIN_PRODUCTS_URL);
    const { api, user } = setup('/admin/products', [net.handler]);
    await screen.findByRole('table', { name: 'Danh sách sản phẩm quản trị' });
    const before = api.products.length;

    await user.click(screen.getByRole('button', { name: 'Thêm sản phẩm' }));
    const dialog = await screen.findByRole('dialog', { name: 'Thêm sản phẩm' });
    await within(dialog).findByRole('option', { name: 'Áo' });
    await user.type(within(dialog).getByLabelText('Tên sản phẩm'), 'Mũ len');
    await user.type(within(dialog).getByLabelText('Giá (VND)'), '90000');
    await user.selectOptions(within(dialog).getByLabelText('Danh mục'), CAT_QUAN);
    await user.click(within(dialog).getByRole('button', { name: 'Lưu' }));

    expect(await within(dialog).findByRole('alert')).toHaveTextContent(
      'Không lưu được sản phẩm, vui lòng thử lại.',
    );
    expect(within(dialog).getByLabelText('Tên sản phẩm')).toHaveValue('Mũ len');
    expect(api.products).toHaveLength(before);

    net.heal();
    await user.click(within(dialog).getByRole('button', { name: 'Lưu' }));
    expect(await screen.findByText('Đã thêm sản phẩm “Mũ len”.')).toBeInTheDocument();
  });

  it('upload ảnh lỗi mạng sau khi đã tạo SP → lỗi dưới ô ảnh + thông báo SP đã tạo; Lưu lại chỉ upload', async () => {
    const net = flaky('post', ADMIN_PRODUCT_IMAGE_URL);
    const { api, user } = setup('/admin/products', [net.handler]);
    await screen.findByRole('table', { name: 'Danh sách sản phẩm quản trị' });

    await user.click(screen.getByRole('button', { name: 'Thêm sản phẩm' }));
    const dialog = await screen.findByRole('dialog', { name: 'Thêm sản phẩm' });
    await within(dialog).findByRole('option', { name: 'Áo' });
    await user.type(within(dialog).getByLabelText('Tên sản phẩm'), 'Khăn');
    await user.type(within(dialog).getByLabelText('Giá (VND)'), '50000');
    await user.selectOptions(within(dialog).getByLabelText('Danh mục'), CAT_QUAN);
    await user.upload(
      within(dialog).getByLabelText('Ảnh sản phẩm'),
      new File([new Uint8Array(64)], 'khan.png', { type: 'image/png' }),
    );
    await user.click(within(dialog).getByRole('button', { name: 'Lưu' }));

    expect(
      await screen.findByText('Không tải được ảnh lên, vui lòng thử lại.'),
    ).toBeInTheDocument();
    expect(screen.getByText(/Đã tạo sản phẩm “Khăn” nhưng chưa tải được ảnh/)).toBeInTheDocument();
    expect(api.find('POST', ADMIN_PRODUCTS_URL)).toHaveLength(1);

    net.heal();
    await user.click(screen.getByRole('button', { name: 'Lưu' }));

    expect(await screen.findByText('Đã thêm sản phẩm “Khăn”.')).toBeInTheDocument();
    expect(api.find('POST', ADMIN_PRODUCTS_URL)).toHaveLength(1); // không tạo trùng
    const created = api.products.find((p) => p.name === 'Khăn');
    expect(created?.imageUrl).toBeTruthy();
  });
});
