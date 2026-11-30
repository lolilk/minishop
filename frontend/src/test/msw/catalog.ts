import { delay, http, HttpResponse } from 'msw';
import type {
  CategoryDto,
  PagedResultOfProductSummaryDto,
  ProductDetailDto,
} from '@/shared/api/generated/model';

export const PRODUCTS_URL = '/api/v1/products';
export const PRODUCT_URL = '/api/v1/products/:id';
export const CATEGORIES_URL = '/api/v1/categories';

export const CATEGORY_AO: CategoryDto = { id: 'aaaaaaaa-0000-4000-8000-000000000001', name: 'Áo' };
export const CATEGORY_QUAN: CategoryDto = {
  id: 'aaaaaaaa-0000-4000-8000-000000000002',
  name: 'Quần',
};
export const CATEGORIES: CategoryDto[] = [CATEGORY_AO, CATEGORY_QUAN];

function productId(n: number): string {
  return `bbbbbbbb-0000-4000-8000-${String(n).padStart(12, '0')}`;
}

/** 15 sản phẩm: 10 "Áo …" (giá tăng dần), 5 "Quần …". Mặc định trang 12 → 2 trang. */
export function makeProducts(): ProductDetailDto[] {
  return Array.from({ length: 15 }, (_, i) => {
    const n = i + 1;
    const category = n <= 10 ? CATEGORY_AO : CATEGORY_QUAN;
    return {
      id: productId(n),
      name: `${category.name} mẫu ${String(n).padStart(2, '0')}`,
      description: `Mô tả sản phẩm ${String(n)}.`,
      price: 100_000 + n * 10_000,
      categoryId: category.id,
      categoryName: category.name,
    };
  });
}

export interface CatalogApi {
  handlers: ReturnType<typeof http.get>[];
  /** Query string của mọi lần gọi GET /products (theo thứ tự). */
  listRequests: URLSearchParams[];
  /** Id của mọi lần gọi GET /products/{id}. */
  detailRequests: string[];
}

/**
 * Giả lập API catalog trong bộ nhớ: lọc danh mục, tìm chuỗi con không phân biệt hoa thường
 * (không bỏ dấu, như server), sắp xếp, phân trang; chi tiết không có → 404 ProblemDetails.
 */
export function catalogApi(
  products: ProductDetailDto[] = makeProducts(),
  latencyMs = 0,
): CatalogApi {
  const listRequests: URLSearchParams[] = [];
  const detailRequests: string[] = [];

  const handlers = [
    http.get(CATEGORIES_URL, () => HttpResponse.json(CATEGORIES)),
    http.get(PRODUCTS_URL, async ({ request }) => {
      const q = new URL(request.url).searchParams;
      listRequests.push(q);
      if (latencyMs > 0) await delay(latencyMs);
      const page = Number(q.get('page') ?? '1');
      const pageSize = Number(q.get('pageSize') ?? '12');
      const search = q.get('search')?.toLowerCase();
      const categoryId = q.get('categoryId');
      const filtered = products
        .filter((p) => categoryId === null || p.categoryId === categoryId)
        .filter((p) => search === undefined || p.name.toLowerCase().includes(search));
      const sort = q.get('sort') ?? 'newest';
      const sorted = [...filtered].sort((a, b) => {
        if (sort === 'price_asc') return a.price - b.price;
        if (sort === 'price_desc') return b.price - a.price;
        if (sort === 'name_asc') return a.name.localeCompare(b.name, 'vi');
        return b.id.localeCompare(a.id);
      });
      const body: PagedResultOfProductSummaryDto = {
        items: sorted.slice((page - 1) * pageSize, page * pageSize).map((p) => ({
          id: p.id,
          name: p.name,
          price: p.price,
          categoryId: p.categoryId,
          categoryName: p.categoryName,
          ...(p.imageUrl ? { imageUrl: p.imageUrl } : {}),
        })),
        page,
        pageSize,
        totalCount: sorted.length,
        totalPages: Math.ceil(sorted.length / pageSize),
      };
      return HttpResponse.json(body);
    }),
    http.get(PRODUCT_URL, ({ params }) => {
      const id = String(params.id);
      detailRequests.push(id);
      const product = products.find((p) => p.id === id);
      if (!product) {
        return HttpResponse.json(
          { title: 'Not Found', status: 404, code: 'product.not_found' },
          { status: 404, headers: { 'Content-Type': 'application/problem+json' } },
        );
      }
      return HttpResponse.json(product);
    }),
  ];

  return { handlers, listRequests, detailRequests };
}
