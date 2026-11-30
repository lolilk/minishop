import { Link, useSearchParams } from 'react-router';
import { useIsCustomer } from '@/features/cart';
import { formatOrderDate, shortOrderId } from '@/features/orders/order-format';
import { OrderStatusBadge } from '@/features/orders/order-status';
import { useListMyOrders } from '@/shared/api/generated/orders/orders';
import { Pagination } from '@/shared/components/pagination';
import { EmptyPanel, ErrorPanel } from '@/shared/components/status-panels';
import { Button } from '@/shared/components/ui/button';
import { Skeleton } from '@/shared/components/ui/skeleton';
import { useT } from '@/shared/i18n';
import { formatVnd } from '@/shared/lib/format';
import { qk } from '@/shared/lib/query-keys';
import { useDocumentTitle } from '@/shared/lib/use-document-title';

const PAGE_SIZE = 10;

function parsePage(raw: string | null): number {
  const n = Number(raw);
  return Number.isInteger(n) && n >= 1 ? n : 1;
}

/** Màn 7 — Lịch sử đơn của khách (F11), mới nhất trước, phân trang qua `?page=`. */
export function Component() {
  const { t, locale } = useT();
  useDocumentTitle(t('orders.mine'));
  const isCustomer = useIsCustomer();
  const [searchParams] = useSearchParams();
  const page = parsePage(searchParams.get('page'));
  const params = { page, pageSize: PAGE_SIZE };
  const orders = useListMyOrders(params, {
    query: { queryKey: [...qk.myOrders.all, 'list', params], enabled: isCustomer },
  });

  return (
    <div className="flex flex-col gap-4">
      <h1 className="text-2xl font-semibold">{t('orders.mine')}</h1>
      {!isCustomer ? (
        // Route nằm dưới RequireAuth nên tới đây chỉ có thể là tài khoản quản trị (API trả 403).
        <EmptyPanel
          title={t('orders.adminTitle')}
          description={t('orders.adminListDescription')}
          action={
            <Button asChild>
              <Link to="/admin">{t('cart.backToAdmin')}</Link>
            </Button>
          }
        />
      ) : orders.isPending ? (
        <>
          <p role="status" className="sr-only">
            {t('orders.loadingList')}
          </p>
          <div aria-hidden="true" data-testid="orders-skeleton" className="flex flex-col gap-3">
            {Array.from({ length: 3 }, (_, i) => (
              <Skeleton key={i} className="h-20 w-full rounded-xl" />
            ))}
          </div>
        </>
      ) : orders.isError ? (
        <ErrorPanel
          title={t('orders.listError')}
          onRetry={() => void orders.refetch()}
          retrying={orders.isFetching}
        />
      ) : orders.data.items.length === 0 ? (
        <EmptyPanel
          title={page > 1 ? t('orders.pageEmpty') : t('orders.empty')}
          action={
            <Button asChild>
              <Link to="/">{t('orders.startShopping')}</Link>
            </Button>
          }
        />
      ) : (
        <>
          <ul className="flex flex-col gap-3" aria-label={t('orders.listLabel')}>
            {orders.data.items.map((o) => (
              <li key={o.id}>
                <Link
                  to={`/orders/${o.id}`}
                  className="flex flex-wrap items-center justify-between gap-3 rounded-xl border p-4 hover:bg-muted focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none"
                >
                  <div className="flex flex-col gap-1">
                    <span className="font-medium">
                      {t('orders.order')} <span className="font-mono">#{shortOrderId(o.id)}</span>
                    </span>
                    <span className="text-sm text-muted-foreground">
                      <time dateTime={o.createdAt}>{formatOrderDate(o.createdAt, locale)}</time> ·{' '}
                      {t('orders.itemCount', { count: o.itemCount })}
                    </span>
                  </div>
                  <div className="flex items-center gap-3">
                    <OrderStatusBadge status={o.status} />
                    <span className="font-semibold tabular-nums">{formatVnd(o.total, locale)}</span>
                  </div>
                </Link>
              </li>
            ))}
          </ul>
          <Pagination
            page={orders.data.page}
            totalPages={
              orders.data.totalPages ?? Math.ceil(orders.data.totalCount / orders.data.pageSize)
            }
            hrefFor={(p) => `/orders?page=${String(p)}`}
            label={t('pagination.orders')}
          />
        </>
      )}
    </div>
  );
}
