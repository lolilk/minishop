import { ShoppingCart } from 'lucide-react';
import { useEffect } from 'react';
import { Link, useLocation } from 'react-router';
import { hasRole, useAuthStore } from '@/shared/auth';
import { Button } from '@/shared/components/ui/button';
import { useT } from '@/shared/i18n';
import { useAddToCart } from '@/features/cart/mutations';
import { isPendingCartAddFresh, usePendingCartAddStore } from '@/features/cart/pending-add';
import { useCartQuery, useIsCustomer } from '@/features/cart/queries';

const AUTH_PAGES = new Set(['/login', '/register']);

/**
 * Đăng nhập xong thì thực hiện "thêm vào giỏ" đang chờ (khách bấm khi chưa đăng nhập).
 * - Phiên thành `authenticated`: lấy ý định ra (xoá luôn), nếu là Customer và chưa quá hạn thì thêm.
 * - Còn là khách mà đã rời luồng đăng nhập (sang trang khác trang lúc bấm) → bỏ ý định.
 */
function useResumePendingCartAdd() {
  const status = useAuthStore((s) => s.status);
  const pending = usePendingCartAddStore((s) => s.pending);
  const { pathname, search, hash } = useLocation();
  const currentPath = `${pathname}${search}${hash}`;
  const add = useAddToCart();
  const { mutate } = add;

  useEffect(() => {
    if (!pending || status === 'unknown') return;
    const store = usePendingCartAddStore.getState();
    if (status === 'anonymous') {
      if (!AUTH_PAGES.has(pathname) && currentPath !== pending.returnTo) store.forget();
      return;
    }
    const intent = store.take();
    if (!intent || !isPendingCartAddFresh(intent)) return;
    if (!hasRole(useAuthStore.getState().user, 'Customer')) return;
    mutate({ product: intent.product, quantity: intent.quantity });
  }, [status, pending, pathname, currentPath, mutate]);
}

/**
 * Liên kết "Giỏ hàng" + badge tổng số lượng trên header — chỉ cho khách (Customer) đã đăng nhập.
 * Đồng thời thực hiện "thêm vào giỏ" còn chờ sau khi đăng nhập (hook chạy cả khi chưa đăng nhập).
 */
export function CartNavLink() {
  useResumePendingCartAdd();
  const isCustomer = useIsCustomer();
  // Chỉ gắn query giỏ khi là khách: observer của query (dù `enabled: false`) sẽ tạo lại mục `['cart']`
  // trong cache ngay sau `queryClient.clear()` lúc đăng xuất.
  return isCustomer ? <CartLinkWithBadge /> : null;
}

function CartLinkWithBadge() {
  const cart = useCartQuery();
  const count = cart.data?.totalQuantity;
  const { t } = useT();
  const label = count === undefined ? t('cart.title') : t('cart.navLabel', { count });

  return (
    <Button asChild variant="ghost" className="relative h-9">
      <Link to="/cart" aria-label={label}>
        <ShoppingCart aria-hidden="true" className="size-5" />
        <span className="hidden sm:inline">{t('cart.title')}</span>
        {count !== undefined && count > 0 && (
          <span
            aria-hidden="true"
            data-testid="cart-badge"
            className="min-w-5 rounded-full bg-primary px-1.5 text-center text-xs leading-5 font-semibold text-primary-foreground tabular-nums"
          >
            {count > 99 ? '99+' : count}
          </span>
        )}
      </Link>
    </Button>
  );
}
