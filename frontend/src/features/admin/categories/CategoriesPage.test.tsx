import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse, type HttpHandler } from 'msw';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { routes } from '@/app/routes';
import { useAuthStore } from '@/shared/auth';
import { qk } from '@/shared/lib/query-keys';
import { fakeAdminSession, resetAuthStore } from '@/test/auth';
import {
  ADMIN_CATEGORIES_URL,
  adminCatalogApi,
  CAT_PHU_KIEN,
  CAT_QUAN,
} from '@/test/msw/admin-catalog';
import { server } from '@/test/msw/server';
import { renderRoutes } from '@/test/render';

function setup(api = adminCatalogApi(), path = '/admin/categories', overrides: HttpHandler[] = []) {
  // `server.use` sau cùng được ưu tiên → handler ghi đè của test đặt sau handler giả lập.
  server.use(...api.handlers);
  server.use(...overrides);
  const user = userEvent.setup();
  const view = renderRoutes(routes, path, { toaster: true });
  return { api, user, ...view };
}

async function findTable() {
  return screen.findByRole('table', { name: 'Danh sách danh mục' });
}

function rowOf(name: string) {
  const cell = screen.getByRole('cell', { name });
  const row = cell.closest('tr');
  if (!row) throw new Error(`Không thấy dòng ${name}`);
  return within(row);
}

describe('Màn 9 — Admin danh mục', () => {
  beforeEach(() => {
    resetAuthStore();
    useAuthStore.getState().setSession(fakeAdminSession('token-admin'));
  });
  afterEach(resetAuthStore);

  it('skeleton → bảng có số sản phẩm (kể cả đã xoá), gọi API có phân trang', async () => {
    const api = adminCatalogApi();
    const quan = api.categories.find((c) => c.id === CAT_QUAN);
    if (quan) quan.deletedProductCount = 2;
    setup(api);

    expect(await screen.findByTestId('table-skeleton')).toBeInTheDocument();
    expect(screen.getByRole('status')).toHaveTextContent('Đang tải danh mục…');

    const table = await findTable();
    expect(within(table).getAllByRole('row')).toHaveLength(4); // header + 3
    expect(rowOf('Áo').getByRole('cell', { name: '2' })).toBeInTheDocument();
    expect(rowOf('Quần').getByRole('cell', { name: '1 (+2 đã xoá)' })).toBeInTheDocument();
    expect(screen.getByRole('status')).toHaveTextContent('3 danh mục');
    expect(api.find('GET', ADMIN_CATEGORIES_URL)[0]?.search).toBe('?page=1&pageSize=20');
  });

  it('thêm danh mục: Zod chặn tên rỗng (không gọi API) → lưu → toast, dialog đóng, bảng có dòng mới', async () => {
    const { api, user, queryClient } = setup();
    await findTable();
    // Cache public đang có dữ liệu → phải bị invalidate sau khi ghi.
    queryClient.setQueryData(qk.categories, []);

    await user.click(screen.getByRole('button', { name: 'Thêm danh mục' }));
    const dialog = await screen.findByRole('dialog', { name: 'Thêm danh mục' });
    await user.click(within(dialog).getByRole('button', { name: 'Lưu' }));

    const input = within(dialog).getByLabelText('Tên danh mục');
    expect(await within(dialog).findByText('Vui lòng nhập tên danh mục.')).toBeInTheDocument();
    expect(input).toHaveAttribute('aria-invalid', 'true');
    expect(api.find('POST', ADMIN_CATEGORIES_URL)).toHaveLength(0);

    await user.type(input, '  Giày dép  ');
    await user.click(within(dialog).getByRole('button', { name: 'Lưu' }));

    expect(await screen.findByText('Đã thêm danh mục “Giày dép”.')).toBeInTheDocument();
    await waitFor(() => {
      expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    });
    expect(api.find('POST', ADMIN_CATEGORIES_URL)[0]?.body).toEqual({ name: 'Giày dép' });
    expect(await screen.findByRole('cell', { name: 'Giày dép' })).toBeInTheDocument();
    expect(queryClient.getQueryState(qk.categories)?.isInvalidated).toBe(true);
  });

  it('409 category.name_conflict → thông báo của server dưới ô Tên, focus ô, dialog vẫn mở', async () => {
    const { api, user } = setup();
    await findTable();

    await user.click(screen.getByRole('button', { name: 'Thêm danh mục' }));
    const dialog = await screen.findByRole('dialog', { name: 'Thêm danh mục' });
    const input = within(dialog).getByLabelText('Tên danh mục');
    await user.type(input, 'ÁO');
    await user.click(within(dialog).getByRole('button', { name: 'Lưu' }));

    expect(
      await within(dialog).findByText(
        'Danh mục "ÁO" đã tồn tại (tên danh mục không phân biệt hoa thường).',
      ),
    ).toBeInTheDocument();
    expect(input).toHaveAttribute('aria-invalid', 'true');
    expect(input).toHaveFocus();
    expect(api.find('POST', ADMIN_CATEGORIES_URL)).toHaveLength(1);
    expect(screen.getByRole('dialog', { name: 'Thêm danh mục' })).toBeInTheDocument();
  });

  it('400 errors.name từ server → vào đúng ô', async () => {
    const { user } = setup();
    await findTable();
    server.use(
      http.post(ADMIN_CATEGORIES_URL, () =>
        HttpResponse.json(
          { status: 400, title: 'Dữ liệu không hợp lệ', errors: { name: ['Tên từ server sai.'] } },
          { status: 400 },
        ),
      ),
    );

    await user.click(screen.getByRole('button', { name: 'Thêm danh mục' }));
    const dialog = await screen.findByRole('dialog', { name: 'Thêm danh mục' });
    await user.type(within(dialog).getByLabelText('Tên danh mục'), 'Mũ');
    await user.click(within(dialog).getByRole('button', { name: 'Lưu' }));

    expect(await within(dialog).findByText('Tên từ server sai.')).toBeInTheDocument();
    expect(within(dialog).getByLabelText('Tên danh mục')).toHaveFocus();
  });

  it('đổi tên: form điền sẵn tên cũ → PUT → toast, bảng cập nhật; invalidate cả dữ liệu sản phẩm public', async () => {
    const { api, user, queryClient } = setup();
    await findTable();
    queryClient.setQueryData(qk.products.detail('x'), { id: 'x' });

    await user.click(screen.getByRole('button', { name: 'Đổi tên danh mục Quần' }));
    const dialog = await screen.findByRole('dialog', { name: 'Đổi tên danh mục' });
    const input = within(dialog).getByLabelText('Tên danh mục');
    expect(input).toHaveValue('Quần');

    await user.clear(input);
    await user.type(input, 'Quần dài');
    await user.click(within(dialog).getByRole('button', { name: 'Lưu' }));

    expect(await screen.findByText('Đã đổi tên danh mục thành “Quần dài”.')).toBeInTheDocument();
    expect(await screen.findByRole('cell', { name: 'Quần dài' })).toBeInTheDocument();
    expect(api.find('PUT', `${ADMIN_CATEGORIES_URL}/${CAT_QUAN}`)[0]?.body).toEqual({
      name: 'Quần dài',
    });
    expect(queryClient.getQueryState(qk.products.detail('x'))?.isInvalidated).toBe(true);
  });

  it('xoá: hộp xác nhận (Huỷ không gọi API) → Xoá → toast, dòng biến mất', async () => {
    const { api, user } = setup();
    await findTable();
    const deletePath = `${ADMIN_CATEGORIES_URL}/${CAT_PHU_KIEN}`;

    const trigger = screen.getByRole('button', { name: 'Xoá danh mục Phụ kiện' });
    await user.click(trigger);
    let confirm = await screen.findByRole('alertdialog', { name: 'Xoá danh mục?' });
    expect(confirm).toHaveTextContent('Danh mục “Phụ kiện” sẽ bị xoá vĩnh viễn.');
    await user.click(within(confirm).getByRole('button', { name: 'Huỷ' }));
    await waitFor(() => {
      expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument();
    });
    // Focus quay về nút đã mở hộp (bàn phím không bị "lạc").
    await waitFor(() => {
      expect(trigger).toHaveFocus();
    });
    expect(api.find('DELETE', deletePath)).toHaveLength(0);

    await user.click(trigger);
    confirm = await screen.findByRole('alertdialog', { name: 'Xoá danh mục?' });
    await user.click(within(confirm).getByRole('button', { name: 'Xoá danh mục' }));

    expect(await screen.findByText('Đã xoá danh mục “Phụ kiện”.')).toBeInTheDocument();
    await waitFor(() => {
      expect(screen.queryByRole('cell', { name: 'Phụ kiện' })).not.toBeInTheDocument();
    });
    expect(api.find('DELETE', deletePath)).toHaveLength(1);
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument();
  });

  it('xoá danh mục còn sản phẩm → 409 category.has_products → toast nguyên văn server, dòng vẫn còn', async () => {
    const { api, user } = setup();
    await findTable();

    await user.click(screen.getByRole('button', { name: 'Xoá danh mục Quần' }));
    const confirm = await screen.findByRole('alertdialog', { name: 'Xoá danh mục?' });
    await user.click(within(confirm).getByRole('button', { name: 'Xoá danh mục' }));

    expect(
      await screen.findByText(
        'Không thể xoá: danh mục còn 1 sản phẩm. Hãy chuyển hoặc xoá các sản phẩm này trước.',
      ),
    ).toBeInTheDocument();
    await waitFor(() => {
      expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument();
    });
    expect(screen.getByRole('cell', { name: 'Quần' })).toBeInTheDocument();
    expect(api.find('DELETE', `${ADMIN_CATEGORIES_URL}/${CAT_QUAN}`)).toHaveLength(1);
  });

  it('lỗi tải → thông báo + Thử lại → có dữ liệu', async () => {
    let fail = true;
    const { user } = setup(adminCatalogApi(), '/admin/categories', [
      http.get(ADMIN_CATEGORIES_URL, () => {
        if (fail) return new HttpResponse(null, { status: 500 });
        return undefined; // rơi xuống handler giả lập
      }),
    ]);

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Không tải được danh sách danh mục.');
    fail = false;
    await user.click(within(alert).getByRole('button', { name: 'Thử lại' }));
    expect(await findTable()).toBeInTheDocument();
  });

  it('chưa có danh mục → empty state, nút mở dialog thêm', async () => {
    const { user } = setup(adminCatalogApi({ categories: [], products: [] }));

    expect(await screen.findByText('Chưa có danh mục nào')).toBeInTheDocument();
    const [, emptyAction, ...rest] = screen.getAllByRole('button', { name: 'Thêm danh mục' });
    expect(rest).toHaveLength(0);
    if (!emptyAction) throw new Error('Thiếu nút trong empty state');
    await user.click(emptyAction);
    expect(await screen.findByRole('dialog', { name: 'Thêm danh mục' })).toBeInTheDocument();
  });

  it('phân trang theo URL: ?page=2 → request page=2, liên kết trang có aria-current', async () => {
    const many = Array.from({ length: 25 }, (_, i) => ({
      id: `cccccccc-0000-4000-8000-1000000000${String(i).padStart(2, '0')}`,
      name: `Danh mục ${String(i + 1).padStart(2, '0')}`,
      deletedProductCount: 0,
    }));
    const { api } = setup(
      adminCatalogApi({ categories: many, products: [] }),
      '/admin/categories?page=2',
    );

    const table = await findTable();
    expect(within(table).getAllByRole('row')).toHaveLength(6); // header + 5
    expect(api.find('GET', ADMIN_CATEGORIES_URL)[0]?.search).toBe('?page=2&pageSize=20');
    const nav = screen.getByRole('navigation', { name: 'Phân trang danh mục' });
    expect(within(nav).getByRole('link', { name: 'Trang 2' })).toHaveAttribute(
      'aria-current',
      'page',
    );
  });
});
