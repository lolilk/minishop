import { keepPreviousData, queryOptions } from '@tanstack/react-query';
import type { StatsRange } from '@/features/admin/stats/date-range';
import { getAdminDailyOrderStats } from '@/shared/api/generated';
import type { GetAdminDailyOrderStatsParams } from '@/shared/api/generated/model';
import { qk } from '@/shared/lib/query-keys';

/** Tham số gửi server: bỏ ô trống (server áp mặc định), giữ nguyên văn phần còn lại để server kiểm tra. */
export function statsParams(range: StatsRange): GetAdminDailyOrderStatsParams {
  return {
    ...(range.from !== '' && { from: range.from }),
    ...(range.to !== '' && { to: range.to }),
  };
}

/**
 * Thống kê đơn theo ngày. `keepPreviousData`: đổi khoảng thì biểu đồ cũ còn hiện (mờ) tới khi có số mới,
 * không nháy về skeleton. 400 (khoảng sai) không thử lại — `retryTransientErrors` của QueryClient bỏ qua 4xx.
 */
export function dailyOrderStatsQueryOptions(params: GetAdminDailyOrderStatsParams) {
  return queryOptions({
    queryKey: qk.admin.orders.stats.daily(params),
    queryFn: ({ signal }) => getAdminDailyOrderStats(params, undefined, signal),
    placeholderData: keepPreviousData,
  });
}
