import { keepPreviousData, queryOptions } from '@tanstack/react-query';
import { getProduct, listCategories, listProducts } from '@/shared/api/generated';
import type { ListProductsParams } from '@/shared/api/generated/model';
import { qk } from '@/shared/lib/query-keys';

/** Thời gian coi chi tiết sản phẩm là "mới": prefetch khi hover không gọi lại nếu vừa tải. */
export const PRODUCT_DETAIL_STALE_TIME = 60_000;

export function productListQueryOptions(params: ListProductsParams) {
  return queryOptions({
    queryKey: qk.products.list(params),
    queryFn: ({ signal }) => listProducts(params, undefined, signal),
    // Chuyển trang/lọc: giữ dữ liệu cũ trên màn hình cho tới khi có dữ liệu mới (không nhấp nháy).
    placeholderData: keepPreviousData,
  });
}

export function productDetailQueryOptions(id: string) {
  return queryOptions({
    queryKey: qk.products.detail(id),
    queryFn: ({ signal }) => getProduct(id, undefined, signal),
    staleTime: PRODUCT_DETAIL_STALE_TIME,
  });
}

export function categoriesQueryOptions() {
  return queryOptions({
    queryKey: qk.categories,
    queryFn: ({ signal }) => listCategories(undefined, signal),
    // Danh mục ít đổi; admin sửa danh mục sẽ invalidate `qk.categories` (T3.6).
    staleTime: 5 * 60_000,
  });
}
