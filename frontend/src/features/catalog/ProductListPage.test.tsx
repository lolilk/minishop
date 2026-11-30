import { act, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse, type HttpHandler } from 'msw';
import { describe, expect, it } from 'vitest';
import { routes } from '@/app/routes';
import { qk } from '@/shared/lib/query-keys';
import {
  CATEGORY_AO,
  CATEGORY_QUAN,
  PRODUCTS_URL,
  catalogApi,
  makeProducts,
} from '@/test/msw/catalog';
import { server } from '@/test/msw/server';
import { renderRoutes } from '@/test/render';

const nbsp = (s: string) => s.replace(/\s/gu, ' ');

/** `overrides` đặt sau handler của catalogApi → được ưu tiên (MSW dùng handler thêm sau cùng trước). */
function setup(initialEntry = '/', api = catalogApi(), overrides: HttpHandler[] = []) {
  server.use(...api.handlers);
  if (overrides.length > 0) server.use(...overrides);
  const user = userEvent.setup();
  const rendered = renderRoutes(routes, initialEntry);
  const search = () => new URLSearchParams(rendered.router.state.location.search);
  return { ...rendered, api, user, search };
}

async function findCards() {
  const list = await screen.findByRole('list', { name: 'Danh sách sản phẩm' });
  return within(list).getAllByRole('article');
}

function lastListRequest(api: ReturnType<typeof catalogApi>) {
  const last = api.listRequests.at(-1);
  if (!last) throw new Error('Chưa có request GET /products');
  return Object.fromEntries(last.entries());
}

describe('Màn danh sách sản phẩm', () => {
  it('skeleton → lưới sản phẩm: giá VND, ảnh placeholder có nhãn, live region báo số kết quả', async () => {
    const { api } = setup('/', catalogApi(makeProducts(), 30));

    expect(await screen.findByTestId('product-grid-skeleton')).toBeInTheDocument();
    expect(screen.getByRole('status')).toHaveTextContent('Đang tải sản phẩm…');

    const cards = await findCards();
    expect(cards).toHaveLength(12);
    expect(screen.queryByTestId('product-grid-skeleton')).not.toBeInTheDocument();
    expect(screen.getByRole('status')).toHaveTextContent('Tìm thấy 15 sản phẩm, trang 1/2');

    // newest: id lớn nhất trước → "Quần mẫu 15", giá 250.000 ₫
    const first = cards[0];
    if (!first) throw new Error('no card');
    expect(within(first).getByRole('link', { name: 'Quần mẫu 15' })).toHaveAttribute(
      'href',
      '/products/bbbbbbbb-0000-4000-8000-000000000015',
    );
    expect(nbsp(within(first).getByText(/₫/u).textContent)).toBe('250.000 ₫');
    expect(within(first).getByRole('img', { name: 'Quần mẫu 15 — chưa có ảnh' })).toBeVisible();

    expect(lastListRequest(api)).toEqual({ page: '1', pageSize: '12', sort: 'newest' });
  });

  it('ảnh thật: lazy, có width/height cố định và alt mô tả; ảnh đầu tiên ưu tiên tải ngay', async () => {
    const products = makeProducts().map((p) => ({ ...p, imageUrl: `/uploads/${p.id}.webp` }));
    setup('/', catalogApi(products));

    const cards = await findCards();
    const [firstImg, secondImg] = cards.map((card) => within(card).getByRole('img'));
    expect(firstImg).toHaveAttribute('alt', 'Ảnh sản phẩm Quần mẫu 15');
    expect(firstImg).toHaveAttribute('loading', 'eager');
    expect(firstImg).toHaveAttribute('fetchpriority', 'high');
    expect(secondImg).toHaveAttribute('loading', 'lazy');
    expect(secondImg).toHaveAttribute('width', '400');
    expect(secondImg).toHaveAttribute('height', '300');
  });

  it('URL → UI: đọc page, categoryId, search, sort từ URL và gửi đúng tham số', async () => {
    const { api } = setup(`/?categoryId=${CATEGORY_AO.id}&search=%C3%A1o&sort=price_desc&page=1`);

    await findCards();
    expect(lastListRequest(api)).toEqual({
      page: '1',
      pageSize: '12',
      sort: 'price_desc',
      categoryId: CATEGORY_AO.id,
      search: 'áo',
    });
    expect(screen.getByLabelText('Tìm sản phẩm')).toHaveValue('áo');
    await waitFor(() => {
      expect(screen.getByLabelText('Danh mục')).toHaveValue(CATEGORY_AO.id);
    });
    expect(screen.getByLabelText('Sắp xếp')).toHaveValue('price_desc');
    expect(screen.getByRole('link', { name: 'Áo mẫu 10' })).toBeInTheDocument();
  });

  it('URL có giá trị không hợp lệ → bỏ qua/chuẩn hoá, không gửi tham số sai lên server', async () => {
    const longSearch = 'a'.repeat(120);
    const { api } = setup(
      `/?page=-3&sort=DROP%20TABLE&categoryId=khong-phai-uuid&search=${longSearch}`,
    );

    await screen.findByRole('status');
    await waitFor(() => {
      expect(api.listRequests).toHaveLength(1);
    });
    expect(lastListRequest(api)).toEqual({
      page: '1',
      pageSize: '12',
      sort: 'newest',
      search: 'a'.repeat(100),
    });
  });

  it('lọc danh mục → URL có categoryId và về trang 1; Back khôi phục bộ lọc trước', async () => {
    const { user, router, search, api } = setup('/?page=2');
    await findCards();
    expect(lastListRequest(api).page).toBe('2');

    await user.selectOptions(await screen.findByLabelText('Danh mục'), CATEGORY_QUAN.name);

    await waitFor(() => {
      expect(search().get('categoryId')).toBe(CATEGORY_QUAN.id);
    });
    expect(search().has('page')).toBe(false);
    expect(await screen.findByRole('link', { name: 'Quần mẫu 11' })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: /^Áo/u })).not.toBeInTheDocument();
    expect(lastListRequest(api)).toMatchObject({ page: '1', categoryId: CATEGORY_QUAN.id });

    await act(() => router.navigate(-1));
    expect(router.state.location.search).toBe('?page=2');
    expect(screen.getByLabelText('Danh mục')).toHaveValue('');
  });

  it('sắp xếp → URL sort=price_asc, về trang 1, sản phẩm rẻ nhất lên đầu', async () => {
    const { user, search } = setup('/?page=2');
    await findCards();

    await user.selectOptions(screen.getByLabelText('Sắp xếp'), 'Giá tăng dần');

    await waitFor(() => {
      expect(search().get('sort')).toBe('price_asc');
    });
    expect(search().has('page')).toBe(false);
    await waitFor(async () => {
      const [first] = await findCards();
      expect(first).toHaveTextContent('Áo mẫu 01');
    });
  });

  it('tìm kiếm có debounce: chỉ gọi API một lần sau khi ngừng gõ, đổi URL và về trang 1', async () => {
    const { user, search, api, router } = setup('/?page=2');
    await findCards();
    const requestsBefore = api.listRequests.length;

    const box = screen.getByRole('searchbox', { name: 'Tìm sản phẩm' });
    await user.type(box, 'quần');

    // Ngay sau khi gõ: chưa ghi URL, chưa gọi API cho từng ký tự.
    expect(search().has('search')).toBe(false);
    expect(api.listRequests).toHaveLength(requestsBefore);

    await waitFor(() => {
      expect(search().get('search')).toBe('quần');
    });
    expect(search().has('page')).toBe(false);
    // Chờ kết quả mới (trong lúc tải, keepPreviousData vẫn hiện dòng trạng thái của trang cũ).
    await waitFor(() => {
      expect(screen.getByRole('status')).toHaveTextContent('Tìm thấy 5 sản phẩm');
    });
    const searched = api.listRequests.slice(requestsBefore);
    expect(searched.map((q) => q.get('search'))).toEqual(['quần']);

    // Back → URL cũ, ô tìm kiếm trống lại.
    await act(() => router.navigate(-1));
    expect(router.state.location.search).toBe('?page=2');
    expect(box).toHaveValue('');
  });

  it('Enter trong ô tìm kiếm → tìm ngay không chờ debounce', async () => {
    const { user, search } = setup('/');
    await findCards();

    await user.type(screen.getByLabelText('Tìm sản phẩm'), 'mẫu 1{Enter}');

    expect(search().get('search')).toBe('mẫu 1');
  });

  it('phân trang: nav có nhãn, trang hiện tại aria-current, bấm trang 2 → URL page=2', async () => {
    const { user, search } = setup('/?sort=name_asc');
    await findCards();

    const nav = screen.getByRole('navigation', { name: 'Phân trang sản phẩm' });
    expect(within(nav).getByRole('link', { name: 'Trang 1' })).toHaveAttribute(
      'aria-current',
      'page',
    );
    expect(within(nav).queryByRole('link', { name: 'Trang trước' })).not.toBeInTheDocument();

    await user.click(within(nav).getByRole('link', { name: 'Trang 2' }));

    expect(search().get('page')).toBe('2');
    expect(search().get('sort')).toBe('name_asc');
    await waitFor(() => {
      expect(screen.getByRole('link', { name: 'Trang 2' })).toHaveAttribute('aria-current', 'page');
    });
    expect(await screen.findByRole('status')).toHaveTextContent('trang 2/2');
    expect(await findCards()).toHaveLength(3);
    expect(screen.queryByRole('link', { name: 'Trang sau' })).not.toBeInTheDocument();

    await user.click(screen.getByRole('link', { name: 'Trang trước' }));
    expect(search().has('page')).toBe(false);
  });

  it('tìm không có kết quả → empty state; "Xoá bộ lọc" đưa về danh sách đầy đủ', async () => {
    const { user, search } = setup(`/?search=ao&categoryId=${CATEGORY_AO.id}&sort=price_asc`);

    // Server không bỏ dấu: "ao" không khớp "Áo".
    expect(await screen.findByText('Không tìm thấy sản phẩm phù hợp')).toBeInTheDocument();
    expect(screen.getByRole('status')).toHaveTextContent('Không tìm thấy sản phẩm nào');
    expect(
      screen.queryByRole('navigation', { name: 'Phân trang sản phẩm' }),
    ).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Xoá bộ lọc' }));

    expect(search().has('search')).toBe(false);
    expect(search().has('categoryId')).toBe(false);
    expect(search().get('sort')).toBe('price_asc');
    expect(screen.getByLabelText('Tìm sản phẩm')).toHaveValue('');
    expect(await findCards()).toHaveLength(12);
  });

  it('lỗi tải danh sách → thông báo + "Thử lại" gọi lại API và hiện dữ liệu', async () => {
    let failures = 1;
    const failOnce = http.get(PRODUCTS_URL, () => {
      if (failures > 0) {
        failures -= 1;
        return HttpResponse.json({ title: 'Internal Server Error', status: 500 }, { status: 500 });
      }
      return undefined; // lần sau: rơi xuống handler của catalogApi
    });
    const { user } = setup('/', catalogApi(), [failOnce]);

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Không tải được danh sách sản phẩm.');
    expect(alert).not.toHaveTextContent('500');

    await user.click(within(alert).getByRole('button', { name: 'Thử lại' }));

    expect(await findCards()).toHaveLength(12);
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });

  it('trang vượt quá dữ liệu → thông báo + liên kết về trang cuối', async () => {
    const { user, search } = setup('/?page=9');

    expect(await screen.findByText('Trang này không có sản phẩm')).toBeInTheDocument();
    await user.click(screen.getByRole('link', { name: 'Về trang cuối' }));

    expect(search().get('page')).toBe('2');
    expect(await findCards()).toHaveLength(3);
  });

  it('hover/focus thẻ sản phẩm → prefetch chi tiết (một lần); mở chi tiết không gọi API lần nữa', async () => {
    const { user, api, queryClient } = setup('/');
    const id = 'bbbbbbbb-0000-4000-8000-000000000015';
    await findCards();

    const link = screen.getByRole('link', { name: 'Quần mẫu 15' });
    await user.hover(link);
    await waitFor(() => {
      expect(api.detailRequests).toEqual([id]);
    });
    await waitFor(() => {
      expect(queryClient.getQueryData(qk.products.detail(id))).toMatchObject({
        name: 'Quần mẫu 15',
      });
    });

    // Hover lại / focus bằng bàn phím trong staleTime → dùng cache, không gọi thêm.
    await user.unhover(link);
    await user.hover(link);
    link.focus();

    await user.click(link);
    expect(
      await screen.findByRole('heading', { level: 1, name: 'Quần mẫu 15' }),
    ).toBeInTheDocument();
    expect(screen.queryByTestId('product-detail-skeleton')).not.toBeInTheDocument();
    expect(api.detailRequests).toEqual([id]);

    // "Quay lại danh sách" giữ nguyên bộ lọc của trang danh sách.
    expect(screen.getByRole('link', { name: 'Quay lại danh sách' })).toHaveAttribute('href', '/');
  });

  it('focus thẻ bằng bàn phím cũng prefetch chi tiết', async () => {
    const { api } = setup('/');
    await findCards();

    act(() => {
      screen.getByRole('link', { name: 'Áo mẫu 10' }).focus();
    });

    await waitFor(() => {
      expect(api.detailRequests).toEqual(['bbbbbbbb-0000-4000-8000-000000000010']);
    });
  });
});
