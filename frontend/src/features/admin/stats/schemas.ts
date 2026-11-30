import { z } from 'zod';
import { dayCount, isStatsDate, STATS_MAX_DAYS } from '@/features/admin/stats/date-range';
import { lazyMessage, translate } from '@/shared/i18n';

/**
 * Form khoảng ngày tuỳ chọn — rule khớp `GetDailyOrderStatsQueryValidator`: ngày `yyyy-MM-dd` trong
 * 2000-01-01 … 9998-12-31, `from ≤ to` (lỗi ở ô "Từ ngày"), tối đa 90 ngày (lỗi ở ô "Đến ngày").
 * Server vẫn kiểm lại; link sửa tay sai đi thẳng tới server và lỗi 400 hiện dưới đúng ô.
 */
export const statsRangeSchema = z
  .object({
    from: z
      .string()
      .min(1, { ...lazyMessage('admin.stats.validation.fromRequired'), abort: true })
      .refine(isStatsDate, lazyMessage('admin.stats.validation.fromInvalid')),
    to: z
      .string()
      .min(1, { ...lazyMessage('admin.stats.validation.toRequired'), abort: true })
      .refine(isStatsDate, lazyMessage('admin.stats.validation.toInvalid')),
  })
  .superRefine(({ from, to }, ctx) => {
    if (!isStatsDate(from) || !isStatsDate(to)) return;
    if (from > to) {
      ctx.addIssue({
        code: 'custom',
        path: ['from'],
        message: translate('admin.stats.validation.order'),
      });
    } else if (dayCount(from, to) > STATS_MAX_DAYS) {
      ctx.addIssue({
        code: 'custom',
        path: ['to'],
        message: translate('admin.stats.validation.tooLong', { max: STATS_MAX_DAYS }),
      });
    }
  });

export type StatsRangeForm = z.infer<typeof statsRangeSchema>;
