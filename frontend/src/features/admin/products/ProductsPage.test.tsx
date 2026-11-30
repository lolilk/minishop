import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse, type HttpHandler } from 'msw';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { routes } from '@/app/routes';
import { useAuthStore } from '@/shared/auth';
import { qk } from '@/shared/lib/query-keys';
import { fakeAdminSession, fakeSession, resetAuthStore } from '@/test/auth';
import {
  ADMIN_PRODUCTS_URL,
  adminCatalogApi,
  CAT_AO,
  CAT_QUAN,
  P_AO_KHOAC,
  P_AO_THUN,
  P_QUAN_JEAN,
} from '@/test/msw/admin-catalog';
import { server } from '@/test/msw/server';
import { renderRoutes } from '@/test/render';

const imagePath = (id: string) => `${ADMIN_PRODUCTS_URL}/${id}/image`;
const productPath = (id: string) => `${ADMIN_PRODUCTS_URL}/${id}`;

function setup(api = adminCatalogApi(), overrides: HttpHandler[] = [], path = '/admin/products') {
  server.use(...api.handlers);
  server.use(...overrides);
  // applyAccept: false → thử được cả file sai loại (trình duyệt vẫn cho chọn "Tất cả file").
  const user = userEvent.setup({ applyAccept: false });
  const view = renderRoutes(routes, path, { toaster: true });
  return { api, user, ...view };
}

async function findTable() {
  return screen.findByRole('table', { name: 'Danh sách sản phẩm quản trị' });
}

function rowOf(name: string) {
  const row = screen.getByText(name, { selector: 'span' }).closest('tr');
  if (!row) throw new Error(`Không thấy dòng ${name}`);
  return within(row);
}

function pngFile(name = 'anh.png', size = 1024): File {
  return new File([new Uint8Array(size)], name, { type: 'image/png' });
}

async function openCreateDialog(user: ReturnType<typeof userEvent.setup>) {
  await user.click(screen.getByRole('button', { name: 'Thêm sản phẩm' }));
  const dialog = await screen.findByRole('dialog', { name: 'Thêm sản phẩm' });
  // Chờ danh mục (public) tải xong để chọn được.
  await within(dialog).findByRole('option', { name: 'Áo' });
  return dialog;
}

async function fillProduct(
  user: ReturnType<typeof userEvent.setup>,
  dialog: HTMLElement,
  { name, price, categoryId }: { name: string; price: string; categoryId: string },
) {
  await user.type(within(dialog).getByLabelText('Tên sản phẩm'), name);
  await user.type(within(dialog).getByLabelText('Giá (VND)'), price);
  await user.selectOptions(within(dialog).getByLabelText('Danh mục'), categoryId);
}

describe('Màn 10 — Admin sản phẩm', () => {
  let objectUrls = 0;
  const createObjectURL = vi.fn(() => {
    objectUrls += 1;
    return `blob:preview-${String(objectUrls)}`;
  });
  const revokeObjectURL = vi.fn();

  beforeEach(() => {
    resetAuthStore();
    useAuthStore.getState().setSession(fakeAdminSession('token-admin'));
    objectUrls = 0;
    // jsdom không có URL.createObjectURL — giả lập để kiểm preview + thu hồi.
    createObjectURL.mockClear();
    revokeObjectURL.mockClear();
    URL.createObjectURL = createObjectURL;
    URL.revokeObjectURL = revokeObjectURL;
  });
  afterEach(resetAuthStore);

  it('skeleton → bảng gồm cả SP ẩn: ảnh/placeholder có nhãn, giá VND, trạng thái hiển thị', async () => {
    const { api } = setup();

    expect(await screen.findByTestId('table-skeleton')).toBeInTheDocument();
    await findTable();

    expect(screen.getByRole('status')).toHaveTextContent('3 sản phẩm (gồm cả sản phẩm đang ẩn)');
    expect(rowOf('Quần jean').getByRole('img', { name: 'Ảnh sản phẩm Quần jean' })).toHaveAttribute(
      'src',
      '/uploads/products/quan-jean.png',
    );
    expect(
      rowOf('Áo thun').getByRole('img', { name: 'Áo thun — chưa có ảnh' }),
    ).toBeInTheDocument();
    expect(rowOf('Quần jean').getByText('250.000 ₫')).toBeInTheDocument();
    expect(
      rowOf('Áo khoác').getByRole('switch', { name: 'Hiện Áo khoác ở trang khách' }),
    ).not.toBeChecked();
    expect(
      rowOf('Áo thun').getByRole('switch', { name: 'Hiện Áo thun ở trang khách' }),
    ).toBeChecked();
    expect(api.find('GET', ADMIN_PRODUCTS_URL)[0]?.search).toBe('?page=1&pageSize=20');
  });

  it('thêm sản phẩm có ảnh: preview → POST rồi upload multipart field "file" → toast, bảng có ảnh mới', async () => {
    const { api, user, queryClient } = setup();
    await findTable();
    queryClient.setQueryData(qk.products.list({ page: 1 }), { items: [] });

    const dialog = await openCreateDialog(user);
    await fillProduct(user, dialog, { name: 'Mũ len', price: '250.000', categoryId: CAT_QUAN });
    expect(within(dialog).getByText('Số nguyên đồng — sẽ hiển thị: 250.000 ₫')).toBeInTheDocument();
    await user.type(within(dialog).getByLabelText('Mô tả (không bắt buộc)'), '  Ấm áp  ');

    await user.upload(within(dialog).getByLabelText('Ảnh sản phẩm'), pngFile('mu-len.png'));
    expect(
      within(dialog).getByRole('img', { name: 'Xem trước ảnh mới của Mũ len' }),
    ).toHaveAttribute('src', 'blob:preview-1');

    await user.click(within(dialog).getByRole('button', { name: 'Lưu' }));

    expect(await screen.findByText('Đã thêm sản phẩm “Mũ len”.')).toBeInTheDocument();
    await waitFor(() => {
      expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    });
    expect(api.find('POST', ADMIN_PRODUCTS_URL)[0]?.body).toEqual({
      name: 'Mũ len',
      description: 'Ấm áp',
      price: 250_000,
      categoryId: CAT_QUAN,
      isVisible: true,
    });
    const created = api.products.find((p) => p.name === 'Mũ len');
    expect(created).toBeDefined();
    const upload = api.find('POST', imagePath(created?.id ?? ''))[0];
    expect(upload?.body).toMatchObject({
      contentType: expect.stringContaining('multipart/form-data') as unknown,
      file: { name: 'mu-len.png', size: 1024, type: 'image/png' },
    });
    expect(await screen.findByRole('img', { name: 'Ảnh sản phẩm Mũ len' })).toHaveAttribute(
      'src',
      `/uploads/products/${created?.id ?? ''}.png`,
    );
    // Preview được thu hồi khi dialog đóng (không rò bộ nhớ); cache public bị invalidate.
    expect(revokeObjectURL).toHaveBeenCalledWith('blob:preview-1');
    expect(queryClient.getQueryState(qk.products.list({ page: 1 }))?.isInvalidated).toBe(true);
  });

  it('Zod chặn dữ liệu sai trước khi gọi API (rule khớp backend)', async () => {
    const { api, user } = setup();
    await findTable();
    const dialog = await openCreateDialog(user);

    await user.type(within(dialog).getByLabelText('Giá (VND)'), '12,5');
    await user.click(within(dialog).getByRole('button', { name: 'Lưu' }));

    expect(await within(dialog).findByText('Vui lòng nhập tên sản phẩm.')).toBeInTheDocument();
    expect(
      within(dialog).getByText(
        'Giá phải là số nguyên đồng (VND không có số lẻ), vd. 250000 hoặc 250.000.',
      ),
    ).toBeInTheDocument();
    expect(within(dialog).getByText('Vui lòng chọn danh mục.')).toBeInTheDocument();
    expect(within(dialog).getByLabelText('Tên sản phẩm')).toHaveFocus();

    const price = within(dialog).getByLabelText('Giá (VND)');
    await user.clear(price);
    await user.type(price, '1000000001');
    await user.click(within(dialog).getByRole('button', { name: 'Lưu' }));
    expect(await within(dialog).findByText('Giá tối đa 1.000.000.000 ₫.')).toBeInTheDocument();
    await user.clear(price);
    await user.type(price, '0');
    await user.click(within(dialog).getByRole('button', { name: 'Lưu' }));
    expect(await within(dialog).findByText('Giá phải lớn hơn 0.')).toBeInTheDocument();

    expect(api.find('POST', ADMIN_PRODUCTS_URL)).toHaveLength(0);
  });

  it('ảnh sai loại / quá 2 MB bị chặn ở client: báo dưới ô, không preview, không gửi', async () => {
    const { api, user } = setup();
    await findTable();
    const dialog = await openCreateDialog(user);
    const input = within(dialog).getByLabelText('Ảnh sản phẩm');

    await user.upload(input, new File(['GIF89a'], 'dong.gif', { type: 'image/gif' }));
    expect(within(dialog).getByText('Chỉ nhận ảnh JPEG, PNG hoặc WebP.')).toBeInTheDocument();
    expect(input).toHaveAttribute('aria-invalid', 'true');

    await user.upload(input, pngFile('to.png', 2 * 1024 * 1024 + 1));
    expect(within(dialog).getByText('Ảnh tối đa 2 MB.')).toBeInTheDocument();
    expect(within(dialog).queryByRole('img', { name: /Xem trước/ })).not.toBeInTheDocument();
    expect(createObjectURL).not.toHaveBeenCalled();

    // Chọn file hợp lệ → hết lỗi, có preview.
    await user.upload(input, pngFile('ok.png', 2 * 1024 * 1024));
    expect(within(dialog).queryByText('Ảnh tối đa 2 MB.')).not.toBeInTheDocument();
    expect(within(dialog).getByRole('img', { name: /Xem trước ảnh mới/ })).toBeInTheDocument();
    expect(api.requests.filter((r) => r.method === 'POST')).toHaveLength(0);
  });

  it('400 từ server (errors.price, errors.categoryId) → vào đúng ô, focus ô lỗi đầu tiên', async () => {
    const { user } = setup(adminCatalogApi(), [
      http.post(ADMIN_PRODUCTS_URL, () =>
        HttpResponse.json(
          {
            status: 400,
            title: 'Dữ liệu không hợp lệ',
            errors: {
              categoryId: ['Danh mục không tồn tại.'],
              price: ['Giá phải là số nguyên đồng (VND không có số lẻ).'],
            },
          },
          { status: 400 },
        ),
      ),
    ]);
    await findTable();
    const dialog = await openCreateDialog(user);
    await fillProduct(user, dialog, { name: 'Mũ', price: '100000', categoryId: CAT_AO });
    await user.click(within(dialog).getByRole('button', { name: 'Lưu' }));

    expect(await within(dialog).findByText('Danh mục không tồn tại.')).toBeInTheDocument();
    expect(
      within(dialog).getByText('Giá phải là số nguyên đồng (VND không có số lẻ).'),
    ).toBeInTheDocument();
    expect(within(dialog).getByLabelText('Giá (VND)')).toHaveFocus();
    expect(within(dialog).getByLabelText('Danh mục')).toHaveAttribute('aria-invalid', 'true');
  });

  it('upload ảnh 400 errors.file → lỗi dưới ô ảnh; SP đã tạo → form chuyển sang sửa, Lưu lại chỉ upload', async () => {
    let rejectUpload = true;
    const { api, user } = setup(adminCatalogApi(), [
      http.post(`${ADMIN_PRODUCTS_URL}/:id/image`, () => {
        if (!rejectUpload) return undefined;
        return HttpResponse.json(
          {
            status: 400,
            title: 'Dữ liệu không hợp lệ',
            errors: { file: ['Chỉ nhận ảnh JPEG, PNG hoặc WebP (kiểm tra theo nội dung file).'] },
          },
          { status: 400 },
        );
      }),
    ]);
    await findTable();
    const dialog = await openCreateDialog(user);
    await fillProduct(user, dialog, { name: 'Khăn', price: '90000', categoryId: CAT_AO });
    const input = within(dialog).getByLabelText('Ảnh sản phẩm');
    await user.upload(input, pngFile('gia-mao.png'));
    await user.click(within(dialog).getByRole('button', { name: 'Lưu' }));

    expect(
      await within(dialog).findByText(
        'Chỉ nhận ảnh JPEG, PNG hoặc WebP (kiểm tra theo nội dung file).',
      ),
    ).toBeInTheDocument();
    expect(input).toHaveAttribute('aria-invalid', 'true');
    // Focus chuyển tới ô ảnh khi form hết busy (input hết disabled) — có thể sau lần render hiện lỗi.
    await waitFor(() => {
      expect(input).toHaveFocus();
    });
    expect(within(dialog).getByRole('status')).toHaveTextContent(
      'Đã tạo sản phẩm “Khăn” nhưng chưa tải được ảnh.',
    );
    expect(screen.getByRole('dialog', { name: 'Sửa sản phẩm' })).toBeInTheDocument();
    expect(api.find('POST', ADMIN_PRODUCTS_URL)).toHaveLength(1);
    expect(screen.queryByText('Đã thêm sản phẩm “Khăn”.')).not.toBeInTheDocument();

    rejectUpload = false;
    await user.upload(input, pngFile('that.png'));
    await user.click(within(dialog).getByRole('button', { name: 'Lưu' }));

    expect(await screen.findByText('Đã thêm sản phẩm “Khăn”.')).toBeInTheDocument();
    expect(api.find('POST', ADMIN_PRODUCTS_URL)).toHaveLength(1); // không tạo trùng
    expect(api.requests.filter((r) => r.method === 'PUT')).toHaveLength(0);
    const created = api.products.find((p) => p.name === 'Khăn');
    // Lần 1 do handler ghi đè (400) trả lời; lần 2 tới API giả lập với file mới.
    const uploads = api.find('POST', imagePath(created?.id ?? ''));
    expect(uploads).toHaveLength(1);
    expect(uploads[0]?.body).toMatchObject({ file: { name: 'that.png' } });
  });

  it('sửa: form điền sẵn, PUT gửi kèm version đọc được → toast, bảng cập nhật', async () => {
    const { api, user } = setup();
    await findTable();

    await user.click(screen.getByRole('button', { name: 'Sửa sản phẩm Áo thun' }));
    const dialog = await screen.findByRole('dialog', { name: 'Sửa sản phẩm' });
    expect(within(dialog).getByLabelText('Tên sản phẩm')).toHaveValue('Áo thun');
    expect(within(dialog).getByLabelText('Mô tả (không bắt buộc)')).toHaveValue('Cotton 100%.');
    await within(dialog).findByRole('option', { name: 'Áo' });
    expect(within(dialog).getByLabelText('Danh mục')).toHaveValue(CAT_AO);
    expect(within(dialog).queryByLabelText('Hiện ngay ở trang khách')).not.toBeInTheDocument();

    const price = within(dialog).getByLabelText('Giá (VND)');
    expect(price).toHaveValue('150000');
    await user.clear(price);
    await user.type(price, '175000');
    await user.click(within(dialog).getByRole('button', { name: 'Lưu' }));

    expect(await screen.findByText('Đã lưu sản phẩm “Áo thun”.')).toBeInTheDocument();
    expect(api.find('PUT', productPath(P_AO_THUN))[0]?.body).toEqual({
      name: 'Áo thun',
      description: 'Cotton 100%.',
      price: 175_000,
      categoryId: CAT_AO,
      version: 10,
    });
    expect(await screen.findByText('175.000 ₫')).toBeInTheDocument();
  });

  it('409 concurrency_conflict → toast, form tải lại bản mới nhất (version mới), Lưu lại thành công', async () => {
    const { api, user } = setup();
    await findTable();

    await user.click(screen.getByRole('button', { name: 'Sửa sản phẩm Áo thun' }));
    const dialog = await screen.findByRole('dialog', { name: 'Sửa sản phẩm' });
    await within(dialog).findByRole('option', { name: 'Áo' });

    // Admin khác lưu trước: tên + version trên server đổi.
    const stored = api.products.find((p) => p.id === P_AO_THUN);
    if (!stored) throw new Error('seed');
    stored.name = 'Áo thun (bản B)';
    stored.version = 99;

    const price = within(dialog).getByLabelText('Giá (VND)');
    await user.clear(price);
    await user.type(price, '160000');
    await user.click(within(dialog).getByRole('button', { name: 'Lưu' }));

    expect(
      await screen.findByText('Dữ liệu đã bị người khác thay đổi, vui lòng tải lại'),
    ).toBeInTheDocument();
    expect(await within(dialog).findByRole('status')).toHaveTextContent(
      'Sản phẩm vừa được thay đổi ở nơi khác.',
    );
    expect(within(dialog).getByLabelText('Tên sản phẩm')).toHaveValue('Áo thun (bản B)');
    expect(within(dialog).getByLabelText('Giá (VND)')).toHaveValue('150000');
    expect(api.find('PUT', productPath(P_AO_THUN))[0]?.body).toMatchObject({ version: 10 });
    expect(api.find('GET', productPath(P_AO_THUN))).toHaveLength(1);

    await user.clear(within(dialog).getByLabelText('Giá (VND)'));
    await user.type(within(dialog).getByLabelText('Giá (VND)'), '160000');
    await user.click(within(dialog).getByRole('button', { name: 'Lưu' }));

    expect(await screen.findByText('Đã lưu sản phẩm “Áo thun (bản B)”.')).toBeInTheDocument();
    const puts = api.find('PUT', productPath(P_AO_THUN));
    expect(puts).toHaveLength(2);
    expect(puts[1]?.body).toMatchObject({ version: 99, price: 160_000, name: 'Áo thun (bản B)' });
  });

  it('ẩn/hiện: gửi isVisible, toast; version mới được tải lại nên form sửa ngay sau đó không bị 409', async () => {
    const { api, user, queryClient } = setup();
    await findTable();
    queryClient.setQueryData(qk.products.detail(P_AO_KHOAC), { id: P_AO_KHOAC });

    const toggle = rowOf('Áo khoác').getByRole('switch', { name: 'Hiện Áo khoác ở trang khách' });
    await user.click(toggle);

    expect(await screen.findByText('Đã hiện “Áo khoác” ở trang khách.')).toBeInTheDocument();
    expect(api.find('POST', `${productPath(P_AO_KHOAC)}/visibility`)[0]?.body).toEqual({
      isVisible: true,
    });
    await waitFor(() => {
      expect(toggle).toBeEnabled();
    });
    expect(toggle).toBeChecked();
    expect(rowOf('Áo khoác').getByText('Đang hiện')).toBeInTheDocument();
    expect(queryClient.getQueryState(qk.products.detail(P_AO_KHOAC))?.isInvalidated).toBe(true);

    const newVersion = api.products.find((p) => p.id === P_AO_KHOAC)?.version;
    expect(newVersion).not.toBe(20);

    await user.click(screen.getByRole('button', { name: 'Sửa sản phẩm Áo khoác' }));
    const dialog = await screen.findByRole('dialog', { name: 'Sửa sản phẩm' });
    await within(dialog).findByRole('option', { name: 'Áo' });
    await user.type(within(dialog).getByLabelText('Tên sản phẩm'), ' dày');
    await user.click(within(dialog).getByRole('button', { name: 'Lưu' }));

    expect(await screen.findByText('Đã lưu sản phẩm “Áo khoác dày”.')).toBeInTheDocument();
    expect(api.find('PUT', productPath(P_AO_KHOAC))[0]?.body).toMatchObject({
      version: newVersion,
    });

    // Ẩn lại.
    await user.click(rowOf('Áo khoác dày').getByRole('switch'));
    expect(await screen.findByText('Đã ẩn “Áo khoác dày” khỏi trang khách.')).toBeInTheDocument();
  });

  it('xoá: xác nhận bằng hộp thoại → DELETE → toast, dòng biến mất', async () => {
    const { api, user } = setup();
    await findTable();

    await user.click(screen.getByRole('button', { name: 'Xoá sản phẩm Quần jean' }));
    const confirm = await screen.findByRole('alertdialog', { name: 'Xoá sản phẩm?' });
    expect(api.find('DELETE', productPath(P_QUAN_JEAN))).toHaveLength(0);
    await user.click(within(confirm).getByRole('button', { name: 'Xoá sản phẩm' }));

    expect(await screen.findByText('Đã xoá sản phẩm “Quần jean”.')).toBeInTheDocument();
    await waitFor(() => {
      expect(screen.queryByText('Quần jean', { selector: 'span' })).not.toBeInTheDocument();
    });
    expect(api.find('DELETE', productPath(P_QUAN_JEAN))).toHaveLength(1);
  });

  it('lỗi tải → Thử lại; không có sản phẩm → empty state', async () => {
    let fail = true;
    const { user } = setup(adminCatalogApi({ products: [] }), [
      http.get(ADMIN_PRODUCTS_URL, () => {
        if (fail) return new HttpResponse(null, { status: 500 });
        return undefined;
      }),
    ]);

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Không tải được danh sách sản phẩm.');
    fail = false;
    await user.click(within(alert).getByRole('button', { name: 'Thử lại' }));

    expect(await screen.findByText('Chưa có sản phẩm nào')).toBeInTheDocument();
  });

  it('Customer vào /admin/products → 403, không gọi API quản trị', async () => {
    resetAuthStore();
    useAuthStore.getState().setSession(fakeSession('token-customer'));
    const { api } = setup();

    expect(
      await screen.findByRole('heading', { name: 'Bạn không có quyền truy cập trang này' }),
    ).toBeInTheDocument();
    expect(api.find('GET', ADMIN_PRODUCTS_URL)).toHaveLength(0);
  });
});
