/** Số dòng mỗi trang của bảng quản trị (server cho phép 1–100, mặc định 20). */
export const ADMIN_PAGE_SIZE = 20;
/** Giới hạn trang của server (`MaxPage`) — vượt thì về trang 1 thay vì gửi request nhận 400. */
export const ADMIN_MAX_PAGE = 10_000;

/** Đọc `?page=` của bảng quản trị: số nguyên 1–10000, khác → 1 (không bao giờ gửi tham số gây 400). */
export function parseAdminPage(searchParams: URLSearchParams): number {
  const raw = searchParams.get('page');
  if (raw === null || !/^\d{1,5}$/.test(raw)) return 1;
  const page = Number(raw);
  return page >= 1 && page <= ADMIN_MAX_PAGE ? page : 1;
}

/** Query string của một trang (trang 1 → bỏ `page` cho link gọn). */
export function adminPageSearch(page: number): string {
  return page <= 1 ? '' : `?page=${String(page)}`;
}

/** Tổng số trang (server có thể không gửi `totalPages`). */
export function totalPagesOf(data: { totalCount: number; pageSize: number; totalPages?: number }) {
  return data.totalPages ?? Math.ceil(data.totalCount / data.pageSize);
}
