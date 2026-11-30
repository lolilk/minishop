import { zodResolver } from '@hookform/resolvers/zod';
import { useQuery } from '@tanstack/react-query';
import { useId, type ReactNode } from 'react';
import { useForm } from 'react-hook-form';
import { useSearchParams } from 'react-router';
import { DailyOrdersChart } from '@/features/admin/stats/DailyOrdersChart';
import {
  dayCount,
  parseStatsRange,
  presetRange,
  STATS_MAX_DATE,
  STATS_MIN_DATE,
  STATS_PRESETS,
  statsSearch,
  todayInShop,
  type StatsPreset,
} from '@/features/admin/stats/date-range';
import { dailyOrderStatsQueryOptions, statsParams } from '@/features/admin/stats/queries';
import { statsRangeSchema, type StatsRangeForm } from '@/features/admin/stats/schemas';
import { StatsDataTable } from '@/features/admin/stats/StatsDataTable';
import { validationErrors } from '@/shared/api/problem';
import { EmptyPanel, ErrorPanel } from '@/shared/components/status-panels';
import { TextField } from '@/shared/components/text-field';
import { Button } from '@/shared/components/ui/button';
import { Skeleton } from '@/shared/components/ui/skeleton';
import { useT } from '@/shared/i18n';
import { formatCalendarDate, formatNumber, formatVnd } from '@/shared/lib/format';
import { cn } from '@/shared/lib/utils';
import { useDocumentTitle } from '@/shared/lib/use-document-title';

/** Lỗi 400 của server theo field (`errors.from`/`errors.to`, so khớp không phân biệt hoa thường). */
function serverFieldErrors(error: unknown) {
  const errors = validationErrors(error);
  if (!errors) return undefined;
  const lower = new Map(Object.entries(errors).map(([k, v]) => [k.toLowerCase(), v]));
  const from = lower.get('from')?.[0];
  const to = lower.get('to')?.[0];
  lower.delete('from');
  lower.delete('to');
  const other = [...lower.values()].flat().join(' ');
  return { from, to, other: other === '' ? undefined : other };
}

function StatsSkeleton() {
  return (
    <div data-testid="stats-skeleton" aria-hidden="true" className="flex flex-col gap-4">
      <div className="grid grid-cols-2 gap-3 sm:grid-cols-3">
        {[0, 1, 2].map((i) => (
          <Skeleton
            key={i}
            className={cn('h-[92px] rounded-xl', i === 2 && 'col-span-2 sm:col-span-1')}
          />
        ))}
      </div>
      <Skeleton className="h-[330px] rounded-xl" />
    </div>
  );
}

interface StatCardProps {
  label: string;
  value: string;
  hint?: string;
  className?: string;
}

function StatCard({ label, value, hint, className }: StatCardProps) {
  return (
    <li
      className={cn(
        'flex flex-col gap-1 rounded-xl border bg-card p-4 text-card-foreground',
        className,
      )}
    >
      <span className="text-sm text-muted-foreground">{label}</span>
      <span className="text-2xl font-semibold tabular-nums">{value}</span>
      {hint !== undefined && <span className="text-xs text-muted-foreground">{hint}</span>}
    </li>
  );
}

/**
 * Admin — Thống kê đơn theo ngày (N10). Route riêng `/admin/stats` (không đặt đầu trang Đơn hàng): trang đơn đã có
 * bộ lọc + phân trang trên URL, gộp thêm khoảng ngày sẽ lẫn tham số; biểu đồ tách chunk lazy riêng nên người
 * chỉ xử lý đơn không phải tải. Khoảng ngày nằm trên URL (`?range=7` hoặc `?from=…&to=…`).
 */
export function Component() {
  const { t, locale } = useT();
  useDocumentTitle(t('admin.stats.pageTitle'));
  const [searchParams, setSearchParams] = useSearchParams();
  const today = todayInShop();
  const range = parseStatsRange(searchParams, today);
  const stats = useQuery(dailyOrderStatsQueryOptions(statsParams(range)));
  const formId = useId();

  const form = useForm<StatsRangeForm>({
    resolver: zodResolver(statsRangeSchema),
    // `values`: đổi khoảng bằng preset/URL → ô ngày cập nhật theo.
    values: { from: range.from, to: range.to },
  });

  const server = stats.isError ? serverFieldErrors(stats.error) : undefined;
  const fromError = form.formState.errors.from?.message ?? server?.from;
  const toError = form.formState.errors.to?.message ?? server?.to;

  const applyPreset = (days: StatsPreset) => {
    form.clearErrors();
    setSearchParams(new URLSearchParams(statsSearch(presetRange(days, today))));
  };

  const onSubmit = form.handleSubmit((values) => {
    setSearchParams(
      new URLSearchParams(statsSearch({ kind: 'custom', from: values.from, to: values.to })),
    );
  });

  const data = stats.data;
  let statusText = '';
  if (stats.isPending || stats.isPlaceholderData) statusText = t('admin.stats.loading');
  else if (data)
    statusText = t('admin.stats.rangeSummary', {
      from: formatCalendarDate(data.from, 'medium', locale),
      to: formatCalendarDate(data.to, 'medium', locale),
      count: dayCount(data.from, data.to),
    });

  let content: ReactNode;
  if (stats.isPending) {
    content = <StatsSkeleton />;
  } else if (stats.isError) {
    content = server ? (
      <p role="alert" className="rounded-xl border border-dashed px-4 py-8 text-center text-sm">
        {server.other ?? t('admin.stats.invalidRange')}
      </p>
    ) : (
      <ErrorPanel
        title={t('admin.stats.loadError')}
        retrying={stats.isFetching}
        onRetry={() => {
          void stats.refetch();
        }}
      />
    );
  } else {
    const days = stats.data.days;
    const totalOrders = days.reduce((sum, d) => sum + d.orderCount, 0);
    const totalRevenue = days.reduce((sum, d) => sum + d.revenue, 0);
    const totalCancelled = days.reduce((sum, d) => sum + d.cancelledCount, 0);
    const isLast90 = range.kind === 'preset' && range.days === 90;
    content = (
      <div
        aria-busy={stats.isPlaceholderData}
        className={cn('flex min-w-0 flex-col gap-4', stats.isPlaceholderData && 'opacity-60')}
      >
        {/* 375px: hai thẻ số đếm chung một hàng, doanh thu (chuỗi dài) chiếm cả hàng dưới. */}
        <ul aria-label={t('admin.stats.totals')} className="grid grid-cols-2 gap-3 sm:grid-cols-3">
          <StatCard
            label={t('admin.stats.card.orders')}
            value={formatNumber(totalOrders, locale)}
            hint={t('admin.stats.card.ordersHint')}
          />
          <StatCard
            label={t('admin.stats.card.cancelled')}
            value={formatNumber(totalCancelled, locale)}
          />
          <StatCard
            label={t('admin.stats.card.revenue')}
            value={formatVnd(totalRevenue, locale)}
            hint={t('admin.stats.card.revenueHint')}
            className="col-span-2 sm:col-span-1"
          />
        </ul>
        {totalOrders === 0 ? (
          <EmptyPanel
            title={t('admin.stats.empty')}
            description={t('admin.stats.emptyHint')}
            action={
              isLast90 ? undefined : (
                <Button
                  variant="outline"
                  onClick={() => {
                    applyPreset(90);
                  }}
                >
                  {t('admin.stats.viewLast90')}
                </Button>
              )
            }
          />
        ) : (
          <>
            <div className="rounded-xl border p-3 sm:p-4">
              <DailyOrdersChart days={days} />
            </div>
            <StatsDataTable days={days} />
          </>
        )}
      </div>
    );
  }

  return (
    <section className="flex min-w-0 flex-col gap-4" aria-labelledby="admin-stats-heading">
      <div className="flex flex-col gap-1">
        <h1 id="admin-stats-heading" className="text-2xl font-semibold">
          {t('admin.stats.pageTitle')}
        </h1>
        <p className="text-sm text-muted-foreground">{t('admin.stats.intro')}</p>
      </div>

      <div className="flex flex-col gap-3 lg:flex-row lg:items-end lg:gap-6">
        <div role="group" aria-label={t('admin.stats.presets')} className="flex flex-wrap gap-2">
          {STATS_PRESETS.map((days) => {
            const pressed = range.kind === 'preset' && range.days === days;
            return (
              <Button
                key={days}
                type="button"
                variant={pressed ? 'default' : 'outline'}
                aria-pressed={pressed}
                aria-label={t('admin.stats.presetLabel', { days })}
                className="h-10"
                onClick={() => {
                  applyPreset(days);
                }}
              >
                {t('admin.stats.preset', { days })}
              </Button>
            );
          })}
        </div>

        <form
          noValidate
          aria-label={t('admin.stats.customRange')}
          className="flex flex-wrap items-start gap-3"
          onSubmit={(event) => {
            void onSubmit(event);
          }}
        >
          <div className="min-w-0 flex-1 sm:w-40 sm:flex-none">
            <TextField
              id={`${formId}-from`}
              type="date"
              label={t('admin.stats.from')}
              min={STATS_MIN_DATE}
              max={STATS_MAX_DATE}
              error={fromError}
              {...form.register('from')}
            />
          </div>
          <div className="min-w-0 flex-1 sm:w-40 sm:flex-none">
            <TextField
              id={`${formId}-to`}
              type="date"
              label={t('admin.stats.to')}
              min={STATS_MIN_DATE}
              max={STATS_MAX_DATE}
              error={toError}
              {...form.register('to')}
            />
          </div>
          {/* Màn rộng: căn nút theo hàng ô nhập (nhãn ~1.25rem + gap); màn hẹp: nút xuống dòng, rộng hết. */}
          <Button
            type="submit"
            variant="outline"
            className="h-10 w-full sm:mt-[1.625rem] sm:w-auto"
          >
            {t('admin.stats.apply')}
          </Button>
        </form>
      </div>

      <p role="status" className="text-sm text-muted-foreground">
        {statusText}
      </p>
      {content}
    </section>
  );
}
