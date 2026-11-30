import { zodResolver } from '@hookform/resolvers/zod';
import { useQueryClient } from '@tanstack/react-query';
import { AlertTriangle } from 'lucide-react';
import { useId, type ReactNode } from 'react';
import { useForm } from 'react-hook-form';
import { Link, useNavigate } from 'react-router';
import { toast } from 'sonner';
import { useCartQuery, useIsCustomer } from '@/features/cart';
import {
  ADDRESS_MAX_LENGTH,
  checkoutSchema,
  normalizePhone,
  type CheckoutFormValues,
} from '@/features/orders/checkout-schema';
import { shortOrderId } from '@/features/orders/order-format';
import { usePlaceOrder } from '@/shared/api/generated/orders/orders';
import {
  applyProblemToForm,
  problemCode,
  problemMessage,
  problemStatus,
} from '@/shared/api/problem';
import { EmptyPanel, ErrorPanel } from '@/shared/components/status-panels';
import { TextField } from '@/shared/components/text-field';
import { Button } from '@/shared/components/ui/button';
import { Label } from '@/shared/components/ui/label';
import { Skeleton } from '@/shared/components/ui/skeleton';
import { Textarea } from '@/shared/components/ui/textarea';
import { translate, useT } from '@/shared/i18n';
import { formatVnd } from '@/shared/lib/format';
import { qk } from '@/shared/lib/query-keys';
import { useDocumentTitle } from '@/shared/lib/use-document-title';

const CHECKOUT_FIELDS = ['name', 'phone', 'address'] as const;

/** Lỗi giỏ (trống / có hàng ngừng bán) → quay về giỏ để khách xem lại. */
const CART_ERROR_CODES = new Set(['order.empty_cart', 'order.product_unavailable']);

function checkoutErrorMessage(error: unknown): string {
  const code = problemCode(error);
  const status = problemStatus(error);
  if (code === 'order.empty_cart') return translate('checkout.error.emptyCart');
  if (code === 'order.product_unavailable') {
    return problemMessage(error) ?? translate('checkout.error.productUnavailable');
  }
  if (code === 'order.checkout_in_progress') {
    return translate('checkout.error.inProgress');
  }
  if (status === 503 || code === 'cart.unavailable') {
    return translate('cart.error.unavailable');
  }
  return translate('checkout.error.failed');
}

function CheckoutSkeleton() {
  return (
    <div aria-hidden="true" data-testid="checkout-skeleton" className="grid gap-6 lg:grid-cols-3">
      <div className="flex flex-col gap-4 lg:col-span-2">
        <Skeleton className="h-10 w-full" />
        <Skeleton className="h-10 w-full" />
        <Skeleton className="h-24 w-full" />
      </div>
      <Skeleton className="h-40 w-full rounded-xl" />
    </div>
  );
}

/** Màn 6 — Đặt hàng (F10, COD): thông tin giao hàng + tóm tắt giỏ. Giá chốt phía server lúc đặt. */
export function Component() {
  const { t, locale } = useT();
  useDocumentTitle(t('checkout.title'));
  const isCustomer = useIsCustomer();
  const cart = useCartQuery();
  const queryClient = useQueryClient();
  const navigate = useNavigate();
  const summaryId = useId();

  const {
    register,
    handleSubmit,
    setError,
    formState: { errors },
  } = useForm<CheckoutFormValues>({
    resolver: zodResolver(checkoutSchema),
    defaultValues: { name: '', phone: '', address: '' },
  });

  const placeOrder = usePlaceOrder({
    mutation: {
      onSuccess: async (result) => {
        await Promise.all([
          queryClient.invalidateQueries({ queryKey: qk.cart }),
          queryClient.invalidateQueries({ queryKey: qk.myOrders.all }),
        ]);
        toast.success(translate('checkout.success', { code: shortOrderId(result.orderId) }));
        void navigate(`/orders/${result.orderId}`, { replace: true });
      },
      onError: (error) => {
        if (applyProblemToForm(error, setError, CHECKOUT_FIELDS)) return;
        const message = checkoutErrorMessage(error);
        const code = problemCode(error);
        if (code !== undefined && CART_ERROR_CODES.has(code)) {
          toast.error(message);
          void queryClient.invalidateQueries({ queryKey: qk.cart });
          void navigate('/cart');
          return;
        }
        setError('root.server', { type: 'server', message });
      },
    },
  });

  const onSubmit = handleSubmit(({ name, phone, address }) => {
    placeOrder.mutate({ data: { name, phone: normalizePhone(phone), address } });
  });

  let content: ReactNode;
  if (!isCustomer) {
    content = (
      <EmptyPanel
        title={t('checkout.adminTitle')}
        description={t('cart.adminDescription')}
        action={
          <Button asChild>
            <Link to="/admin">{t('cart.backToAdmin')}</Link>
          </Button>
        }
      />
    );
  } else if (cart.isPending) {
    content = (
      <>
        <p role="status" className="sr-only">
          {t('cart.loading')}
        </p>
        <CheckoutSkeleton />
      </>
    );
  } else if (cart.isError) {
    content = (
      <ErrorPanel
        title={t('cart.loadError')}
        retrying={cart.isFetching}
        onRetry={() => {
          void cart.refetch();
        }}
      />
    );
  } else if (cart.data.items.length === 0) {
    content = (
      <EmptyPanel
        title={t('cart.empty')}
        description={t('checkout.emptyHint')}
        action={
          <Button asChild>
            <Link to="/">{t('cart.continueShopping')}</Link>
          </Button>
        }
      />
    );
  } else {
    const { items, subtotal, hasUnavailableItems } = cart.data;
    const formError = errors.root?.server?.message;
    const addressError = errors.address?.message;
    content = (
      <div className="grid items-start gap-6 lg:grid-cols-3">
        <form
          noValidate
          aria-label={t('checkout.formLabel')}
          onSubmit={(e) => void onSubmit(e)}
          className="flex flex-col gap-4 lg:col-span-2"
        >
          {formError && (
            <p
              role="alert"
              className="rounded-md border border-destructive/40 px-3 py-2 text-sm text-destructive"
            >
              {formError}
            </p>
          )}
          <TextField
            id="checkout-name"
            label={t('checkout.recipientName')}
            autoComplete="name"
            error={errors.name?.message}
            {...register('name')}
          />
          <TextField
            id="checkout-phone"
            label={t('checkout.phone')}
            type="tel"
            inputMode="tel"
            autoComplete="tel"
            hint={t('checkout.phoneHint')}
            error={errors.phone?.message}
            {...register('phone')}
          />
          <div className="flex flex-col gap-1.5">
            <Label htmlFor="checkout-address">{t('checkout.address')}</Label>
            <Textarea
              id="checkout-address"
              autoComplete="street-address"
              rows={3}
              maxLength={ADDRESS_MAX_LENGTH}
              aria-invalid={addressError ? true : undefined}
              aria-describedby={addressError ? 'checkout-address-error' : undefined}
              {...register('address')}
            />
            {addressError && (
              <p id="checkout-address-error" className="text-sm text-destructive">
                {addressError}
              </p>
            )}
          </div>
          <p className="text-sm text-muted-foreground">{t('checkout.cod')}</p>
          <Button
            type="submit"
            size="lg"
            className="h-11"
            disabled={placeOrder.isPending || hasUnavailableItems}
          >
            {placeOrder.isPending ? t('checkout.placing') : t('checkout.submit')}
          </Button>
        </form>

        <section
          aria-labelledby={summaryId}
          className="flex flex-col gap-4 rounded-xl border p-4 lg:sticky lg:top-4"
        >
          <h2 id={summaryId} className="text-lg font-semibold">
            {t('checkout.summary')}
          </h2>
          <ul aria-label={t('checkout.itemsLabel')} className="flex flex-col gap-2 text-sm">
            {items.map((item) => (
              <li key={item.productId} className="flex justify-between gap-4">
                <span className={item.unavailable ? 'text-muted-foreground line-through' : ''}>
                  {item.name} × {item.quantity}
                  {item.unavailable && (
                    <span className="sr-only">{t('checkout.unavailableSuffix')}</span>
                  )}
                </span>
                <span className="tabular-nums">{formatVnd(item.lineTotal, locale)}</span>
              </li>
            ))}
          </ul>
          <div className="flex justify-between gap-4 border-t pt-3 text-base">
            <span className="font-medium">{t('cart.subtotal')}</span>
            <span data-testid="checkout-subtotal" className="font-bold tabular-nums">
              {formatVnd(subtotal, locale)}
            </span>
          </div>
          <p className="text-xs text-muted-foreground">{t('checkout.priceNote')}</p>
          {hasUnavailableItems && (
            <p
              role="alert"
              className="flex items-start gap-1.5 rounded-lg bg-destructive/10 p-3 text-sm text-destructive"
            >
              <AlertTriangle aria-hidden="true" className="mt-0.5 size-4 shrink-0" />
              {t('checkout.hasUnavailable')}{' '}
              <Link to="/cart" className="underline underline-offset-4">
                {t('checkout.backToCart')}
              </Link>
            </p>
          )}
        </section>
      </div>
    );
  }

  return (
    <div className="flex flex-col gap-6">
      <h1 className="text-2xl font-semibold">{t('checkout.title')}</h1>
      {content}
    </div>
  );
}
