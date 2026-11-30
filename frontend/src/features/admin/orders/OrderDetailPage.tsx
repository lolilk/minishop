import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useEffect, useRef, useState } from 'react';
import { Link, useLocation, useParams } from 'react-router';
import { toast } from 'sonner';
import { ConfirmDialog } from '@/features/admin/components/ConfirmDialog';
import { listSearchFromState } from '@/features/admin/orders/order-filter';
import {
  adminOrderDetailQueryOptions,
  refetchAdminOrder,
  storeAdminOrder,
} from '@/features/admin/orders/queries';
import {
  formatOrderDate,
  OrderStatusBadge,
  OrderStatusStepper,
  shortOrderId,
} from '@/features/orders';
import { cancelAdminOrder, completeAdminOrder, confirmAdminOrder } from '@/shared/api/generated';
import { problemMessage, problemStatus } from '@/shared/api/problem';
import { EmptyPanel, ErrorPanel } from '@/shared/components/status-panels';
import { Button } from '@/shared/components/ui/button';
import { Skeleton } from '@/shared/components/ui/skeleton';
import { translate, useT } from '@/shared/i18n';
import { formatVnd } from '@/shared/lib/format';
import { useDocumentTitle } from '@/shared/lib/use-document-title';

type OrderAction = 'confirm' | 'complete' | 'cancel';

const ACTION_CALL: Record<OrderAction, typeof confirmAdminOrder> = {
  confirm: confirmAdminOrder,
  complete: completeAdminOrder,
  cancel: cancelAdminOrder,
};

/**
 * Màn 11 (chi tiết) — Admin xem đơn của khách (F18) và chuyển trạng thái (F19). Nút chỉ hiện theo cờ
 * `can*` server trả; server vẫn là nơi chặn chính: 409 (sai luồng / người khác vừa sửa) → toast + tải lại.
 */
export function Component() {
  const { id = '' } = useParams();
  const { t, locale } = useT();
  const location = useLocation();
  const listHref = `/admin/orders${listSearchFromState(location.state)}`;
  const queryClient = useQueryClient();
  const order = useQuery(adminOrderDetailQueryOptions(id));
  useDocumentTitle(
    order.data
      ? t('admin.orders.processTitle', { code: shortOrderId(order.data.id) })
      : t('admin.orders.processPageTitle'),
  );
  const [confirmCancelOpen, setConfirmCancelOpen] = useState(false);
  const statusHeadingRef = useRef<HTMLHeadingElement>(null);
  const focusStatusAfterChange = useRef(false);

  // Nút vừa bấm biến mất theo cờ `can*` mới → đưa focus về tiêu đề khu xử lý (không rơi về <body>).
  // Chờ hộp xác nhận đóng hẳn (huỷ đơn) rồi mới chuyển focus.
  const currentStatus = order.data?.status;
  useEffect(() => {
    if (focusStatusAfterChange.current && !confirmCancelOpen) {
      focusStatusAfterChange.current = false;
      statusHeadingRef.current?.focus();
    }
  }, [currentStatus, confirmCancelOpen]);

  const transition = useMutation({
    mutationFn: (action: OrderAction) => ACTION_CALL[action](id),
    onSuccess: async (data, action) => {
      toast.success(translate(`admin.orders.done.${action}`, { code: shortOrderId(data.id) }));
      focusStatusAfterChange.current = true;
      await storeAdminOrder(queryClient, data);
    },
    onError: async (error) => {
      const status = problemStatus(error);
      if (status === 409) {
        toast.error(problemMessage(error) ?? translate('admin.orders.conflict'));
      } else if (status === 404) {
        toast.error(translate('admin.orders.gone'));
      } else {
        toast.error(translate('admin.orders.updateFailed'));
        return;
      }
      await refetchAdminOrder(queryClient, id);
    },
    onSettled: () => {
      setConfirmCancelOpen(false);
    },
  });

  const backLink = (
    <Button asChild variant="outline" className="self-start">
      <Link to={listHref}>{t('orders.backToList')}</Link>
    </Button>
  );

  if (order.isPending) {
    return (
      <>
        <p role="status" className="sr-only">
          {t('orders.loading')}
        </p>
        <div aria-hidden="true" data-testid="order-skeleton" className="flex flex-col gap-4">
          <Skeleton className="h-8 w-64" />
          <Skeleton className="h-24 w-full rounded-xl" />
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
          description={t('admin.orders.notFoundDescription')}
          action={backLink}
        />
      );
    }
    return (
      <ErrorPanel
        title={t('orders.loadError')}
        retrying={order.isFetching}
        onRetry={() => {
          void order.refetch();
        }}
      />
    );
  }

  const o = order.data;
  const code = shortOrderId(o.id);
  const pending = transition.isPending;
  const hasAction = o.canConfirm || o.canComplete || o.canCancel;

  return (
    <div className="flex flex-col gap-6">
      <div className="flex flex-col gap-1">
        <h1 className="text-2xl font-semibold">
          {t('orders.heading')} <span className="font-mono">#{code}</span>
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

      <section
        aria-labelledby="admin-order-status"
        aria-busy={order.isFetching}
        className="flex flex-col gap-3 rounded-xl border p-4"
      >
        <h2
          id="admin-order-status"
          ref={statusHeadingRef}
          tabIndex={-1}
          className="text-lg font-semibold outline-none focus-visible:ring-3 focus-visible:ring-ring/50"
        >
          {t('admin.orders.processHeading')}
        </h2>
        <p className="text-sm">
          {t('orders.statusLabel')} <OrderStatusBadge status={o.status} />
        </p>
        <OrderStatusStepper status={o.status} />
        {hasAction ? (
          <div className="flex flex-wrap gap-2">
            {o.canConfirm && (
              <Button
                disabled={pending}
                onClick={() => {
                  transition.mutate('confirm');
                }}
              >
                {pending && transition.variables === 'confirm'
                  ? t('admin.orders.confirming')
                  : t('admin.orders.confirm')}
              </Button>
            )}
            {o.canComplete && (
              <Button
                disabled={pending}
                onClick={() => {
                  transition.mutate('complete');
                }}
              >
                {pending && transition.variables === 'complete'
                  ? t('admin.orders.updating')
                  : t('admin.orders.complete')}
              </Button>
            )}
            {o.canCancel && (
              <Button
                variant="destructive"
                disabled={pending}
                onClick={() => {
                  setConfirmCancelOpen(true);
                }}
              >
                {t('orders.cancel')}
              </Button>
            )}
          </div>
        ) : (
          <p className="text-sm text-muted-foreground">{t('admin.orders.finished')}</p>
        )}
      </section>

      <section aria-labelledby="admin-order-customer" className="rounded-xl border p-4">
        <h2 id="admin-order-customer" className="mb-3 text-lg font-semibold">
          {t('admin.orders.customerAndShipping')}
        </h2>
        <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 text-sm">
          <dt className="text-muted-foreground">{t('admin.orders.col.customer')}</dt>
          <dd>{o.customer.fullName}</dd>
          <dt className="text-muted-foreground">{t('auth.email')}</dt>
          <dd className="break-all">{o.customer.email}</dd>
          <dt className="text-muted-foreground">{t('orders.recipient')}</dt>
          <dd>{o.shipping.recipientName}</dd>
          <dt className="text-muted-foreground">{t('checkout.phone')}</dt>
          <dd>{o.shipping.phone}</dd>
          <dt className="text-muted-foreground">{t('orders.address')}</dt>
          <dd className="whitespace-pre-line">{o.shipping.address}</dd>
        </dl>
      </section>

      <section aria-labelledby="admin-order-items" className="rounded-xl border p-4">
        <h2 id="admin-order-items" className="mb-3 text-lg font-semibold">
          {t('orders.items')}
        </h2>
        <div className="overflow-x-auto">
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
        </div>
      </section>

      {backLink}

      <ConfirmDialog
        open={confirmCancelOpen}
        onOpenChange={setConfirmCancelOpen}
        title={t('orders.cancelConfirmTitle')}
        description={t('admin.orders.cancelConfirmDescription', {
          code,
          name: o.customer.fullName,
          status: t('orderStatus.Cancelled'),
        })}
        confirmLabel={t('orders.confirmCancel')}
        cancelLabel={t('common.no')}
        pendingLabel={t('orders.cancelling')}
        pending={pending}
        onConfirm={() => {
          transition.mutate('cancel');
        }}
      />
    </div>
  );
}
