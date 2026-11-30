import { keepPreviousData, queryOptions, type QueryClient } from '@tanstack/react-query';
import { getAdminOrder, listAdminOrders } from '@/shared/api/generated';
import type { AdminOrderDetailDto, ListAdminOrdersParams } from '@/shared/api/generated/model';
import { qk } from '@/shared/lib/query-keys';

export function adminOrderListQueryOptions(params: ListAdminOrdersParams) {
  return queryOptions({
    queryKey: qk.admin.orders.list(params),
    queryFn: ({ signal }) => listAdminOrders(params, undefined, signal),
    placeholderData: keepPreviousData,
  });
}

export function adminOrderDetailQueryOptions(id: string) {
  return queryOptions({
    queryKey: qk.admin.orders.detail(id),
    queryFn: ({ signal }) => getAdminOrder(id, undefined, signal),
  });
}

/**
 * Sau khi chuyển trạng thái thành công: ghi ngay DTO server trả (trạng thái + cờ `can*` mới) vào cache
 * chi tiết để nút đổi tức thì, rồi làm mới mọi trang bảng (đơn có thể rời khỏi bộ lọc đang xem) và thống kê
 * theo ngày (số đơn theo trạng thái, doanh thu khi huỷ — N10).
 * Đơn "của tôi" thuộc tài khoản khách nên không nằm trong cache của phiên admin — không cần invalidate.
 */
export function storeAdminOrder(queryClient: QueryClient, order: AdminOrderDetailDto) {
  queryClient.setQueryData(qk.admin.orders.detail(order.id), order);
  return Promise.all([
    queryClient.invalidateQueries({ queryKey: qk.admin.orders.lists }),
    queryClient.invalidateQueries({ queryKey: qk.admin.orders.stats.all }),
  ]);
}

/** Sau 409/404: tải lại chi tiết và bảng để thấy trạng thái thật trên server. */
export function refetchAdminOrder(queryClient: QueryClient, id: string) {
  return Promise.all([
    queryClient.invalidateQueries({ queryKey: qk.admin.orders.detail(id) }),
    queryClient.invalidateQueries({ queryKey: qk.admin.orders.lists }),
  ]);
}
