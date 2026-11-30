import type { ListProductsParams } from '@/shared/api/generated/model';

/** Các kiểu sắp xếp server chấp nhận (whitelist của `ListProductsQueryValidator`). */
export const PRODUCT_SORTS = ['newest', 'price_asc', 'price_desc', 'name_asc'] as const;
export type ProductSort = (typeof PRODUCT_SORTS)[number];

export const DEFAULT_SORT: ProductSort = 'newest';
export const PAGE_SIZE = 12;
/** Giới hạn khớp validator backend: `page` 1–10000, `search` ≤ 100 ký tự (sau trim). */
export const MAX_PAGE = 10_000;
export const SEARCH_MAX_LENGTH = 100;

/** Bộ lọc danh sách sản phẩm, đã chuẩn hoá từ URL. */
export interface ProductListFilter {
  page: number;
  categoryId?: string;
  search?: string;
  sort: ProductSort;
}

const UUID_RE = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/iu;
const EMPTY_UUID = '00000000-0000-0000-0000-000000000000';

export function isUuid(value: string): boolean {
  return UUID_RE.test(value) && value !== EMPTY_UUID;
}

function isProductSort(value: string): value is ProductSort {
  return (PRODUCT_SORTS as readonly string[]).includes(value);
}

/** Trim + cắt còn tối đa 100 ký tự; rỗng → undefined (không lọc). */
export function normalizeSearch(raw: string | null | undefined): string | undefined {
  const trimmed = (raw ?? '').trim().slice(0, SEARCH_MAX_LENGTH).trim();
  return trimmed === '' ? undefined : trimmed;
}

function parsePage(raw: string | null): number {
  if (raw === null || !/^\d{1,5}$/u.test(raw)) return 1;
  const page = Number(raw);
  return page >= 1 && page <= MAX_PAGE ? page : 1;
}

/**
 * Đọc bộ lọc từ URL search params. Giá trị không hợp lệ (page âm/chữ, categoryId không phải uuid,
 * sort lạ, search quá dài) được bỏ qua hoặc chuẩn hoá — không bao giờ gửi lên server để nhận 400.
 */
export function parseProductFilter(params: URLSearchParams): ProductListFilter {
  const filter: ProductListFilter = {
    page: parsePage(params.get('page')),
    sort: DEFAULT_SORT,
  };
  const sort = params.get('sort');
  if (sort !== null && isProductSort(sort)) filter.sort = sort;
  const categoryId = params.get('categoryId');
  if (categoryId !== null && isUuid(categoryId)) filter.categoryId = categoryId.toLowerCase();
  const search = normalizeSearch(params.get('search'));
  if (search !== undefined) filter.search = search;
  return filter;
}

/** Ghi bộ lọc thành search params gọn: bỏ giá trị mặc định (page 1, sort newest). */
export function toSearchParams(filter: ProductListFilter): URLSearchParams {
  const params = new URLSearchParams();
  if (filter.categoryId !== undefined) params.set('categoryId', filter.categoryId);
  if (filter.search !== undefined) params.set('search', filter.search);
  if (filter.sort !== DEFAULT_SORT) params.set('sort', filter.sort);
  if (filter.page > 1) params.set('page', String(filter.page));
  return params;
}

/** Tham số gửi API (và là một phần query key `['products', 'list', params]`). */
export function toListProductsParams(filter: ProductListFilter): ListProductsParams {
  const params: ListProductsParams = { page: filter.page, pageSize: PAGE_SIZE, sort: filter.sort };
  if (filter.categoryId !== undefined) params.categoryId = filter.categoryId;
  if (filter.search !== undefined) params.search = filter.search;
  return params;
}

export function hasActiveFilter(filter: ProductListFilter): boolean {
  return filter.categoryId !== undefined || filter.search !== undefined;
}
