import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse, type HttpHandler } from 'msw';
import { describe, expect, it } from 'vitest';
import { routes } from '@/app/routes';
import { PRODUCT_URL, catalogApi, makeProducts } from '@/test/msw/catalog';
import { server } from '@/test/msw/server';
import { renderRoutes } from '@/test/render';

const ID = 'bbbbbbbb-0000-4000-8000-000000000003';

function setup(path: string, api = catalogApi(makeProducts(), 20), overrides: HttpHandler[] = []) {
  server.use(...api.handlers);
  if (overrides.length > 0) server.use(...overrides);
  const user = userEvent.setup();
  return { ...renderRoutes(routes, path), api, user };
}

describe('Màn chi tiết sản phẩm', () => {
  it('skeleton → ảnh, tên, danh mục, giá VND, mô tả và nút "Thêm vào giỏ" (tắt khi đang khôi phục phiên)', async () => {
    const { api } = setup(`/products/${ID}`);

    expect(await screen.findByTestId('product-detail-skeleton')).toBeInTheDocument();
    expect(screen.getByRole('status')).toHaveTextContent('Đang tải sản phẩm…');

    expect(await screen.findByRole('heading', { level: 1, name: 'Áo mẫu 03' })).toBeInTheDocument();
    expect(screen.queryByTestId('product-detail-skeleton')).not.toBeInTheDocument();
    const article = screen.getByRole('article');
    expect(within(article).getByRole('img', { name: 'Áo mẫu 03 — chưa có ảnh' })).toBeVisible();
    expect(within(article).getByText('Áo')).toBeInTheDocument();
    expect(
      within(article).getByText('130.000 ₫', { normalizer: (s) => s.replace(/\s/gu, ' ') }),
    ).toBeInTheDocument();
    expect(within(article).getByText('Mô tả sản phẩm 3.')).toBeInTheDocument();

    const addToCart = within(article).getByRole('button', { name: 'Thêm vào giỏ' });
    // Store đang `unknown` (chưa biết đã đăng nhập chưa) → nút giữ chỗ nhưng tạm tắt.
    expect(addToCart).toBeDisabled();
    expect(api.detailRequests).toEqual([ID]);
  });

  it('ảnh thật trên trang chi tiết: alt mô tả, kích thước cố định, tải ngay (ảnh LCP)', async () => {
    const products = makeProducts().map((p) => ({ ...p, imageUrl: `/uploads/${p.id}.webp` }));
    setup(`/products/${ID}`, catalogApi(products));

    const img = await screen.findByRole('img', { name: 'Ảnh sản phẩm Áo mẫu 03' });
    expect(img).toHaveAttribute('src', `/uploads/${ID}.webp`);
    expect(img).toHaveAttribute('width', '800');
    expect(img).toHaveAttribute('height', '600');
    expect(img).toHaveAttribute('loading', 'eager');
  });

  it('404 (không có / đang ẩn / đã xoá) → trang "Không tìm thấy sản phẩm" thân thiện', async () => {
    const missing = 'bbbbbbbb-0000-4000-8000-000000000999';
    const { api, user, router } = setup(`/products/${missing}`);

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Không tìm thấy sản phẩm' }),
    ).toBeInTheDocument();
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    // 4xx không thử lại.
    expect(api.detailRequests).toEqual([missing]);

    await user.click(screen.getByRole('link', { name: 'Xem sản phẩm khác' }));
    expect(await screen.findByRole('heading', { level: 1, name: 'Sản phẩm' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/');
  });

  it('id không phải uuid → "Không tìm thấy sản phẩm" ngay, không gọi API', async () => {
    const { api } = setup('/products/khong-hop-le');

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Không tìm thấy sản phẩm' }),
    ).toBeInTheDocument();
    expect(api.detailRequests).toEqual([]);
  });

  it('lỗi server → thông báo + "Thử lại" tải lại được', async () => {
    let failures = 1;
    const failOnce = http.get(PRODUCT_URL, () => {
      if (failures > 0) {
        failures -= 1;
        return HttpResponse.json({ title: 'Internal Server Error', status: 500 }, { status: 500 });
      }
      return undefined;
    });
    const { user } = setup(`/products/${ID}`, catalogApi(), [failOnce]);

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Không tải được thông tin sản phẩm.');

    await user.click(within(alert).getByRole('button', { name: 'Thử lại' }));

    expect(await screen.findByRole('heading', { level: 1, name: 'Áo mẫu 03' })).toBeInTheDocument();
  });

  it('"Quay lại danh sách" giữ nguyên bộ lọc của trang danh sách đã mở', async () => {
    const { user, router } = setup('/?sort=price_asc&page=1', catalogApi());

    await user.click(await screen.findByRole('link', { name: 'Áo mẫu 03' }));
    await screen.findByRole('heading', { level: 1, name: 'Áo mẫu 03' });

    await user.click(screen.getByRole('link', { name: 'Quay lại danh sách' }));

    await waitFor(() => {
      expect(router.state.location.search).toBe('?sort=price_asc');
    });
  });
});
