import { AlertTriangle, ShoppingBag } from 'lucide-react';
import { useId, type ReactNode } from 'react';
import { Link } from 'react-router';
import { EmptyPanel, ErrorPanel } from '@/shared/components/status-panels';
import { Button } from '@/shared/components/ui/button';
import { Skeleton } from '@/shared/components/ui/skeleton';
import { formatVnd } from '@/shared/lib/format';
import { isCartUnavailable } from '@/features/cart/cart-errors';
import { CartLine } from '@/features/cart/components/CartLine';
import { useRemoveCartItem, useUpdateCartItem } from '@/features/cart/mutations';
import { useCartQuery, useIsCustomer } from '@/features/cart/queries';
import { useT } from '@/shared/i18n';
import { useDocumentTitle } from '@/shared/lib/use-document-title';

function ContinueShoppingLink() {
  const { t } = useT();
  return (
    <Button asChild>
      <Link to="/">
        <ShoppingBag aria-hidden="true" />
        {t('cart.continueShopping')}
      </Link>
    </Button>
  );
}

function CartSkeleton() {
  return (
    <div aria-hidden="true" data-testid="cart-skeleton" className="grid gap-6 lg:grid-cols-3">
      <div className="flex flex-col gap-3 lg:col-span-2">
        {[0, 1, 2].map((i) => (
          <div key={i} className="flex gap-3 rounded-xl border p-3 sm:gap-4">
            <Skeleton className="aspect-[4/3] w-20 shrink-0 rounded-lg sm:w-28" />
            <div className="flex flex-1 flex-col gap-2">
              <Skeleton className="h-5 w-2/3" />
              <Skeleton className="h-4 w-1/4" />
              <Skeleton className="mt-auto h-9 w-36" />
            </div>
          </div>
        ))}
      </div>
      <Skeleton className="h-40 w-full rounded-xl" />
    </div>
  );
}

/** Màn 5 — Giỏ hàng (F8, F9): sửa số lượng, bỏ dòng, tạm tính, cảnh báo dòng ngừng bán. */
export function Component() {
  const { t, locale } = useT();
  useDocumentTitle(t('cart.title'));
  const isCustomer = useIsCustomer();
  const cart = useCartQuery();
  const update = useUpdateCartItem();
  const remove = useRemoveCartItem();
  const summaryId = useId();
  const checkoutHintId = useId();

  let content: ReactNode;
  if (!isCustomer) {
    // Route nằm dưới RequireAuth nên tới đây chỉ có thể là tài khoản quản trị (API giỏ trả 403).
    content = (
      <EmptyPanel
        title={t('cart.adminTitle')}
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
        <CartSkeleton />
      </>
    );
  } else if (cart.isError) {
    content = (
      <ErrorPanel
        title={isCartUnavailable(cart.error) ? t('cart.unavailable') : t('cart.loadError')}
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
        description={t('cart.emptyHint')}
        action={<ContinueShoppingLink />}
      />
    );
  } else {
    const { items, totalQuantity, subtotal, hasUnavailableItems } = cart.data;
    content = (
      <div className="grid items-start gap-6 lg:grid-cols-3">
        <ul aria-label={t('cart.itemsLabel')} className="flex flex-col gap-3 lg:col-span-2">
          {items.map((item) => (
            <CartLine
              key={item.productId}
              item={item}
              onQuantityChange={(quantity) => {
                update.mutate({ productId: item.productId, quantity });
              }}
              onRemove={() => {
                remove.mutate({ productId: item.productId });
              }}
            />
          ))}
        </ul>

        <section
          aria-labelledby={summaryId}
          className="flex flex-col gap-4 rounded-xl border p-4 lg:sticky lg:top-4"
        >
          <h2 id={summaryId} className="text-lg font-semibold">
            {t('cart.summary')}
          </h2>
          <dl className="flex flex-col gap-2 text-sm">
            <div className="flex justify-between gap-4">
              <dt className="text-muted-foreground">{t('cart.totalQuantity')}</dt>
              <dd className="tabular-nums">{totalQuantity}</dd>
            </div>
            <div className="flex justify-between gap-4 text-base">
              <dt className="font-medium">{t('cart.subtotal')}</dt>
              <dd data-testid="cart-subtotal" className="font-bold tabular-nums">
                {formatVnd(subtotal, locale)}
              </dd>
            </div>
          </dl>
          {/* Đọc lại tạm tính mỗi khi giỏ đổi (sửa số lượng, bỏ dòng) cho người dùng trình đọc màn hình. */}
          <p role="status" className="sr-only">
            {t('cart.subtotalAnnounce', { amount: formatVnd(subtotal, locale) })}
          </p>
          <p className="text-xs text-muted-foreground">{t('cart.priceNote')}</p>
          {hasUnavailableItems && (
            <p
              role="alert"
              className="flex items-start gap-1.5 rounded-lg bg-destructive/10 p-3 text-sm text-destructive"
            >
              <AlertTriangle aria-hidden="true" className="mt-0.5 size-4 shrink-0" />
              {t('cart.hasUnavailable')}
            </p>
          )}
          {hasUnavailableItems ? (
            <>
              <Button
                type="button"
                size="lg"
                className="h-11"
                disabled
                aria-describedby={checkoutHintId}
              >
                {t('cart.checkout')}
              </Button>
              <p id={checkoutHintId} className="-mt-2 text-xs text-muted-foreground">
                {t('cart.checkoutBlockedHint')}
              </p>
            </>
          ) : (
            <Button asChild size="lg" className="h-11">
              <Link to="/checkout">{t('cart.checkout')}</Link>
            </Button>
          )}
          <Button asChild variant="outline">
            <Link to="/">{t('cart.continueShopping')}</Link>
          </Button>
        </section>
      </div>
    );
  }

  return (
    <div className="flex flex-col gap-6">
      <h1 className="text-2xl font-semibold">{t('cart.title')}</h1>
      {content}
    </div>
  );
}
