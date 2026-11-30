import { keepPreviousData, queryOptions, type QueryClient } from '@tanstack/react-query';
import { getAdminProduct, listAdminProducts } from '@/shared/api/generated';
import type {
  AdminProductDto,
  ListAdminProductsParams,
  PagedResultOfAdminProductDto,
} from '@/shared/api/generated/model';
import { qk } from '@/shared/lib/query-keys';

export function adminProductListQueryOptions(params: ListAdminProductsParams) {
  return queryOptions({
    queryKey: qk.admin.products.list(params),
    queryFn: ({ signal }) => listAdminProducts(params, undefined, signal),
    placeholderData: keepPreviousData,
  });
}

/** Chi tiết admin (có `version` mới nhất) — dùng để tải lại form sau 409 concurrency. */
export function adminProductDetailQueryOptions(id: string) {
  return queryOptions({
    queryKey: qk.admin.products.detail(id),
    queryFn: ({ signal }) => getAdminProduct(id, undefined, signal),
    staleTime: 0,
  });
}

/**
 * Ghi ngay DTO server vừa trả (sau sửa / tải ảnh: `version` mới) vào cache chi tiết và mọi trang bảng
 * đang có sản phẩm này — để lần mở form tiếp theo không gửi `version` cũ (→ 409 oan) trong lúc chờ refetch.
 */
export function storeAdminProduct(queryClient: QueryClient, product: AdminProductDto): void {
  queryClient.setQueryData(qk.admin.products.detail(product.id), product);
  queryClient.setQueriesData<PagedResultOfAdminProductDto>(
    { queryKey: qk.admin.products.lists },
    (page) =>
      page && {
        ...page,
        items: page.items.map((item) => (item.id === product.id ? product : item)),
      },
  );
}
