import { useQuery } from '@tanstack/react-query';
import { useId, type ReactNode } from 'react';
import { Link, useLocation, useSearchParams } from 'react-router';
import { ADMIN_PAGE_SIZE, totalPagesOf } from '@/features/admin/admin-paging';
import { TableSkeleton } from '@/features/admin/components/TableSkeleton';
import {
  adminOrderSearch,
  ORDER_STATUSES,
  parseAdminOrderFilter,
  type AdminOrderFilter,
  type AdminOrderLinkState,
} from '@/features/admin/orders/order-filter';
import { adminOrderListQueryOptions } from '@/features/admin/orders/queries';
import { formatOrderDate, OrderStatusBadge, shortOrderId } from '@/features/orders';
import { Pagination } from '@/shared/components/pagination';
import { EmptyPanel, ErrorPanel } from '@/shared/components/status-panels';
import { Button, buttonVariants } from '@/shared/components/ui/button';
import { Label } from '@/shared/components/ui/label';
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '@/shared/components/ui/table';
import { useT } from '@/shared/i18n';
import { formatVnd } from '@/shared/lib/format';
import { cn } from '@/shared/lib/utils';
import { useDocumentTitle } from '@/shared/lib/use-document-title';

const selectClass =
  'h-9 w-full rounded-lg border border-input bg-background px-2.5 text-sm transition-colors outline-none focus-visible:border-ring focus-visible:ring-3 focus-visible:ring-ring/50 sm:w-56';

/** Màn 11 — Admin đơn hàng (F17): bảng phân trang mới nhất trước, lọc trạng thái đồng bộ URL. */
export function Component() {
  const { t, locale } = useT();
  useDocumentTitle(t('admin.orders.pageTitle'));
  const [searchParams, setSearchParams] = useSearchParams();
  const location = useLocation();
  const filter = parseAdminOrderFilter(searchParams);
  const statusSelectId = useId();
  const orders = useQuery(
    adminOrderListQueryOptions({
      ...(filter.status !== undefined && { status: filter.status }),
      page: filter.page,
      pageSize: ADMIN_PAGE_SIZE,
    }),
  );

  const hrefFor = (page: number) => ({ search: adminOrderSearch({ ...filter, page }) });
  const applyFilter = (next: AdminOrderFilter) => {
    setSearchParams(new URLSearchParams(adminOrderSearch(next)));
  };
  const linkState: AdminOrderLinkState = { listSearch: location.search };

  const data = orders.data;
  const totalPages = data ? totalPagesOf(data) : 0;
  const statusName = filter.status ? t(`orderStatus.${filter.status}`) : undefined;

  let statusText = '';
  // Đang đổi bộ lọc/trang: bảng còn hiện dữ liệu cũ (mờ) — không ghép số cũ với nhãn bộ lọc mới.
  if (orders.isPending || orders.isPlaceholderData) statusText = t('orders.loading');
  else if (data)
    statusText = statusName
      ? t('admin.orders.countWithStatus', { count: data.totalCount, status: statusName })
      : t('admin.orders.count', { count: data.totalCount });

  let content: ReactNode;
  if (orders.isPending) {
    content = <TableSkeleton columns={6} />;
  } else if (orders.isError) {
    content = (
      <ErrorPanel
        title={t('orders.listError')}
        retrying={orders.isFetching}
        onRetry={() => {
          void orders.refetch();
        }}
      />
    );
  } else if (orders.data.totalCount === 0) {
    content = statusName ? (
      <EmptyPanel
        title={t('admin.orders.emptyWithStatus', { status: statusName })}
        action={
          <Button
            variant="outline"
            onClick={() => {
              applyFilter({ status: undefined, page: 1 });
            }}
          >
            {t('admin.orders.viewAll')}
          </Button>
        }
      />
    ) : (
      <EmptyPanel title={t('admin.orders.empty')} description={t('admin.orders.emptyHint')} />
    );
  } else if (orders.data.items.length === 0) {
    content = (
      <EmptyPanel
        title={t('admin.orders.pageEmpty')}
        action={
          <Button asChild>
            <Link to={hrefFor(Math.max(totalPages, 1))}>{t('catalog.lastPage')}</Link>
          </Button>
        }
      />
    );
  } else {
    content = (
      <>
        <Table
          aria-label={t('admin.orders.listLabel')}
          aria-busy={orders.isPlaceholderData}
          className={cn(orders.isPlaceholderData && 'opacity-60')}
        >
          <TableHeader>
            <TableRow>
              <TableHead scope="col">{t('admin.orders.col.code')}</TableHead>
              <TableHead scope="col">{t('admin.orders.col.customer')}</TableHead>
              <TableHead scope="col">{t('admin.orders.col.date')}</TableHead>
              <TableHead scope="col" className="text-right">
                {t('admin.orders.col.total')}
              </TableHead>
              <TableHead scope="col">{t('admin.orders.col.status')}</TableHead>
              <TableHead scope="col" className="text-right">
                {t('admin.col.actions')}
              </TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {orders.data.items.map((order) => {
              const code = shortOrderId(order.id);
              return (
                <TableRow key={order.id}>
                  <TableCell className="font-mono">#{code}</TableCell>
                  <TableCell className="whitespace-normal">
                    <div className="flex min-w-0 flex-col">
                      <span className="font-medium">{order.customerName}</span>
                      <span className="text-xs break-all text-muted-foreground">
                        {order.customerEmail}
                      </span>
                    </div>
                  </TableCell>
                  <TableCell>
                    <time dateTime={order.createdAt}>
                      {formatOrderDate(order.createdAt, locale)}
                    </time>
                  </TableCell>
                  <TableCell className="text-right tabular-nums">
                    <div className="flex flex-col">
                      <span>{formatVnd(order.total, locale)}</span>
                      <span className="text-xs text-muted-foreground">
                        {t('orders.itemCount', { count: order.itemCount })}
                      </span>
                    </div>
                  </TableCell>
                  <TableCell>
                    <OrderStatusBadge status={order.status} />
                  </TableCell>
                  <TableCell className="text-right">
                    <Link
                      to={`/admin/orders/${order.id}`}
                      state={linkState}
                      className={buttonVariants({ variant: 'outline', size: 'sm' })}
                    >
                      {order.canConfirm || order.canComplete
                        ? t('admin.orders.process')
                        : t('admin.orders.view')}{' '}
                      <span className="sr-only">{t('admin.orders.orderCode', { code })}</span>
                    </Link>
                  </TableCell>
                </TableRow>
              );
            })}
          </TableBody>
        </Table>
        <Pagination
          page={filter.page}
          totalPages={totalPages}
          hrefFor={hrefFor}
          label={t('pagination.adminOrders')}
        />
      </>
    );
  }

  return (
    <section className="flex flex-col gap-4" aria-labelledby="admin-orders-heading">
      <h1 id="admin-orders-heading" className="text-2xl font-semibold">
        {t('admin.nav.orders')}
      </h1>
      <div className="flex flex-col gap-1.5">
        <Label htmlFor={statusSelectId}>{t('admin.orders.col.status')}</Label>
        <select
          id={statusSelectId}
          className={selectClass}
          value={filter.status ?? ''}
          onChange={(event) => {
            const status = ORDER_STATUSES.find((s) => s === event.target.value);
            applyFilter({ status, page: 1 });
          }}
        >
          <option value="">{t('admin.orders.allStatuses')}</option>
          {ORDER_STATUSES.map((status) => (
            <option key={status} value={status}>
              {t(`orderStatus.${status}`)}
            </option>
          ))}
        </select>
      </div>
      <p role="status" className="text-sm text-muted-foreground">
        {statusText}
      </p>
      {content}
    </section>
  );
}
