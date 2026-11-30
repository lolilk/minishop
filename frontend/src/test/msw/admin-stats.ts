import { http, HttpResponse } from 'msw';
import { addDays, dayCount } from '@/features/admin/stats/date-range';
import type { DailyOrderStatsDto, DailyOrderStatsItemDto } from '@/shared/api/generated/model';

export const ADMIN_STATS_URL = '/api/v1/admin/orders/stats/daily';

/** Một ngày thống kê; mặc định 0 đơn. `orderCount` tự cộng từ 4 trạng thái như server. */
export function statsDay(
  date: string,
  counts: Partial<Omit<DailyOrderStatsItemDto, 'date' | 'orderCount'>> = {},
): DailyOrderStatsItemDto {
  const day = {
    newCount: 0,
    confirmedCount: 0,
    completedCount: 0,
    cancelledCount: 0,
    revenue: 0,
    ...counts,
  };
  return {
    date,
    orderCount: day.newCount + day.confirmedCount + day.completedCount + day.cancelledCount,
    ...day,
  };
}

/**
 * Giả lập `GET /admin/orders/stats/daily`: trả ĐỦ mọi ngày from…to (như server), ngày có trong `known` lấy số
 * từ đó, còn lại 0. Ghi lại tham số mỗi request để test kiểm query.
 */
export function adminStatsApi(known: readonly DailyOrderStatsItemDto[] = []) {
  const requests: { from: string | null; to: string | null }[] = [];
  const byDate = new Map(known.map((d) => [d.date, d]));
  const handler = http.get(ADMIN_STATS_URL, ({ request }) => {
    const url = new URL(request.url);
    const from = url.searchParams.get('from');
    const to = url.searchParams.get('to');
    requests.push({ from, to });
    if (from === null || to === null) {
      return HttpResponse.json(
        { status: 400, errors: { from: ['Thiếu from/to'] } },
        { status: 400 },
      );
    }
    const days = Array.from({ length: dayCount(from, to) }, (_, i) => {
      const date = addDays(from, i);
      return byDate.get(date) ?? statsDay(date);
    });
    const body: DailyOrderStatsDto = { from, to, timeZone: 'Asia/Ho_Chi_Minh', days };
    return HttpResponse.json(body);
  });
  return { handler, requests };
}
