import { useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { Link, useParams } from 'react-router';
import { toast } from 'sonner';
import { useIsCustomer } from '@/features/cart';
import { formatOrderDate, shortOrderId } from '@/features/orders/order-format';
import { OrderStatusBadge } from '@/features/orders/order-status';
import { OrderStatusStepper } from '@/features/orders/OrderStatusStepper';
import { useCancelMyOrder, useGetMyOrder } from '@/shared/api/generated/orders/orders';
import { problemStatus } from '@/shared/api/problem';
import { EmptyPanel, ErrorPanel } from '@/shared/components/status-panels';
import {
  AlertDialog,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
  AlertDialogTrigger,
} from '@/shared/components/ui/alert-dialog';
import { Button } from '@/shared/components/ui/button';
import { Skeleton } from '@/shared/components/ui/skeleton';
import { translate, useT } from '@/shared/i18n';
import { formatVnd } from '@/shared/lib/format';
import { qk } from '@/shared/lib/query-keys';
import { useDocumentTitle } from '@/shared/lib/use-document-title';

/** Màn 8 — Chi tiết đơn (F12) + huỷ đơn khi còn `New` (F13). Server là nơi chặn chính (409). */
export function Component() {
  const isCustomer = useIsCustomer();
  const { t, locale } = useT();
  const { id = '' } = useParams();
  const queryClient = useQueryClient();
  const [confirmOpen, setConfirmOpen] = useState(false);
  const order = useGetMyOrder(id, {
    query: {
      queryKey: qk.myOrders.detail(id),
      enabled: isCustomer,
    },
  });
  useDocumentTitle(
    order.data
      ? t('orders.titleWithCode', { code: shortOrderId(order.data.id) })
      : t('orders.detailTitle'),
  );
  const cancel = useCancelMyOrder({
    mutation: {
      onSuccess: (data) => {
        queryClient.setQueryData(qk.myOrders.detail(id), data);
        toast.success(translate('orders.cancelled'));
      },
      onError: (error) => {
        toast.error(
          problemStatus(error) === 409
            ? translate('orders.cancelConflict')
            : translate('orders.cancelFailed'),
        );
      },
      onSettled: () => {
        setConfirmOpen(false);
        void queryClient.invalidateQueries({ queryKey: qk.myOrders.all });
      },
    },
  });

  if (!isCustomer) {
    // Route nằm dưới RequireAuth nên tới đây chỉ có thể là tài khoản quản trị (API trả 403).
    return (
      <EmptyPanel
        title={t('orders.adminTitle')}
        description={t('orders.adminDetailDescription')}
        action={
          <Button asChild>
            <Link to="/admin">{t('cart.backToAdmin')}</Link>
          </Button>
        }
      />
    );
  }

  if (order.isPending) {
    return (
      <>
        <p role="status" className="sr-only">
          {t('orders.loading')}
        </p>
        <div aria-hidden="true" data-testid="order-skeleton" className="flex flex-col gap-4">
          <Skeleton className="h-8 w-64" />
          <Skeleton className="h-32 w-full rounded-xl" />
          <Skeleton className="h-24 w-full rounded-xl" />
        </div>
      </>
    );
  }

  if (order.isError) {
    if (problemStatus(order.error) === 404) {
      return (
        <EmptyPanel
          title={t('orders.notFound')}
          description={t('orders.notFoundDescription')}
          action={
            <Button asChild>
              <Link to="/orders">{t('orders.viewMine')}</Link>
            </Button>
          }
        />
      );
    }
    return (
      <ErrorPanel
        title={t('orders.loadError')}
        onRetry={() => void order.refetch()}
        retrying={order.isFetching}
      />
    );
  }

  const o = order.data;
  return (
    <div className="flex flex-col gap-6">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="flex flex-col gap-1">
          <h1 className="text-2xl font-semibold">
            {t('orders.heading')} <span className="font-mono">#{shortOrderId(o.id)}</span>
          </h1>
          <p className="text-sm text-muted-foreground">
            {t('orders.placedAt')}{' '}
            <time dateTime={o.createdAt}>{formatOrderDate(o.createdAt, locale)}</time>
            {o.updatedAt ? (
              <>
                {' '}
                · {t('orders.updatedAt')}{' '}
                <time dateTime={o.updatedAt}>{formatOrderDate(o.updatedAt, locale)}</time>
              </>
            ) : null}
          </p>
        </div>
        <div className="flex items-center gap-3">
          <span className="text-sm">
            {t('orders.statusLabel')} <OrderStatusBadge status={o.status} />
          </span>
          {o.canCancel && (
            <AlertDialog
              open={confirmOpen}
              onOpenChange={(next) => {
                if (!cancel.isPending) setConfirmOpen(next);
              }}
            >
              <AlertDialogTrigger asChild>
                <Button variant="destructive">{t('orders.cancel')}</Button>
              </AlertDialogTrigger>
              <AlertDialogContent>
                <AlertDialogHeader>
                  <AlertDialogTitle>{t('orders.cancelConfirmTitle')}</AlertDialogTitle>
                  <AlertDialogDescription>
                    {t('orders.cancelConfirmDescription', { code: shortOrderId(o.id) })}
                  </AlertDialogDescription>
                </AlertDialogHeader>
                <AlertDialogFooter>
                  <AlertDialogCancel disabled={cancel.isPending}>
                    {t('common.no')}
                  </AlertDialogCancel>
                  <Button
                    variant="destructive"
                    disabled={cancel.isPending}
                    onClick={() => {
                      cancel.mutate({ id: o.id });
                    }}
                  >
                    {cancel.isPending ? t('orders.cancelling') : t('orders.confirmCancel')}
                  </Button>
                </AlertDialogFooter>
              </AlertDialogContent>
            </AlertDialog>
          )}
        </div>
      </div>

      <div className="rounded-xl border p-4">
        <OrderStatusStepper status={o.status} />
      </div>

      <section aria-labelledby="order-items" className="rounded-xl border p-4">
        <h2 id="order-items" className="mb-3 text-lg font-semibold">
          {t('orders.items')}
        </h2>
        <table className="w-full text-sm">
          <thead>
            <tr className="border-b text-left">
              <th scope="col" className="py-2">
                {t('orders.col.product')}
              </th>
              <th scope="col" className="py-2 text-right">
                {t('orders.col.unitPrice')}
              </th>
              <th scope="col" className="py-2 text-right">
                {t('orders.col.quantity')}
              </th>
              <th scope="col" className="py-2 text-right">
                {t('orders.col.lineTotal')}
              </th>
            </tr>
          </thead>
          <tbody>
            {o.items.map((item) => (
              <tr key={item.productId} className="border-b">
                <td className="py-2">{item.productName}</td>
                <td className="py-2 text-right tabular-nums">
                  {formatVnd(item.unitPrice, locale)}
                </td>
                <td className="py-2 text-right tabular-nums">{item.quantity}</td>
                <td className="py-2 text-right tabular-nums">
                  {formatVnd(item.lineTotal, locale)}
                </td>
              </tr>
            ))}
          </tbody>
          <tfoot>
            <tr>
              <th scope="row" colSpan={3} className="pt-3 text-right">
                {t('orders.total')}
              </th>
              <td className="pt-3 text-right font-semibold tabular-nums">
                {formatVnd(o.total, locale)}
              </td>
            </tr>
          </tfoot>
        </table>
      </section>

      <section aria-labelledby="order-shipping" className="rounded-xl border p-4">
        <h2 id="order-shipping" className="mb-3 text-lg font-semibold">
          {t('orders.shippingCod')}
        </h2>
        <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 text-sm">
          <dt className="text-muted-foreground">{t('orders.recipient')}</dt>
          <dd>{o.shipping.recipientName}</dd>
          <dt className="text-muted-foreground">{t('checkout.phone')}</dt>
          <dd>{o.shipping.phone}</dd>
          <dt className="text-muted-foreground">{t('orders.address')}</dt>
          <dd className="whitespace-pre-line">{o.shipping.address}</dd>
        </dl>
      </section>

      <Button asChild variant="outline" className="self-start">
        <Link to="/orders">{t('orders.backToList')}</Link>
      </Button>
    </div>
  );
}
