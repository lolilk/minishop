import { parseAdminPage } from '@/features/admin/admin-paging';
import { OrderStatus } from '@/shared/api/generated/model';

/** Thứ tự trạng thái trong ô lọc (theo vòng đời đơn). */
export const ORDER_STATUSES: readonly OrderStatus[] = [
  OrderStatus.New,
  OrderStatus.Confirmed,
  OrderStatus.Completed,
  OrderStatus.Cancelled,
];

export interface AdminOrderFilter {
  /** `undefined` = mọi trạng thái. */
  status: OrderStatus | undefined;
  page: number;
}

/**
 * Đọc bộ lọc từ URL (`?status=New&page=2`). Server phân biệt hoa thường và trả 400 với giá trị lạ, nên
 * chỉ nhận đúng tên enum; giá trị khác (vd. `new`, `abc`) coi như "Tất cả" thay vì gửi request lỗi.
 */
export function parseAdminOrderFilter(searchParams: URLSearchParams): AdminOrderFilter {
  const raw = searchParams.get('status');
  const status = ORDER_STATUSES.find((s) => s === raw);
  return { status, page: parseAdminPage(searchParams) };
}

/** Query string của bộ lọc (bỏ tham số mặc định cho link gọn): `?status=New&page=2`, `?page=3`, ``. */
export function adminOrderSearch({ status, page }: AdminOrderFilter): string {
  const params = new URLSearchParams();
  if (status !== undefined) params.set('status', status);
  if (page > 1) params.set('page', String(page));
  const query = params.toString();
  return query === '' ? '' : `?${query}`;
}

/** State gửi sang trang chi tiết để nút "Về danh sách" giữ nguyên bộ lọc + trang đang xem. */
export interface AdminOrderLinkState {
  listSearch: string;
}

/** Đọc `listSearch` từ `location.state` (không tin dữ liệu: chỉ nhận chuỗi query bắt đầu bằng `?`). */
export function listSearchFromState(state: unknown): string {
  if (typeof state !== 'object' || state === null || !('listSearch' in state)) return '';
  const value = state.listSearch;
  return typeof value === 'string' && value.startsWith('?') ? value : '';
}
