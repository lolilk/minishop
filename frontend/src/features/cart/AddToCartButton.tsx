import { ShoppingCart } from 'lucide-react';
import { useLocation, useNavigate } from 'react-router';
import type { AuthRedirectState } from '@/features/auth';
import { hasRole, useAuthStore } from '@/shared/auth';
import { Button } from '@/shared/components/ui/button';
import { useT } from '@/shared/i18n';
import { cn } from '@/shared/lib/utils';
import type { CartProductInfo } from '@/features/cart/cart-model';
import { useAddToCart } from '@/features/cart/mutations';
import { usePendingCartAddStore } from '@/features/cart/pending-add';

interface AddToCartButtonProps {
  product: CartProductInfo;
  size?: 'default' | 'lg';
  className?: string;
  /**
   * Thêm tên sản phẩm vào tên nút cho trình đọc màn hình ("Thêm vào giỏ — Áo thun").
   * Bật ở lưới sản phẩm, nơi có nhiều nút giống nhau; trang chi tiết đã có h1 nên không cần.
   */
  nameInLabel?: boolean;
  /** Với tài khoản quản trị: hiện một dòng giải thích thay vì ẩn hẳn (trang chi tiết). */
  adminHint?: boolean;
}

/**
 * Nút "Thêm vào giỏ" (F8).
 * - Khách đã đăng nhập: thêm 1 cái, badge header đổi ngay (optimistic), lỗi thì rollback + toast.
 * - Chưa đăng nhập: ghi nhớ ý định → sang /login (kèm trang quay lại) → đăng nhập xong tự thêm.
 * - Admin: không có giỏ (API trả 403) → không hiện nút.
 * - Đang khôi phục phiên: nút tắt tạm (giữ chỗ, không nhảy layout).
 */
export function AddToCartButton({
  product,
  size = 'default',
  className,
  nameInLabel = false,
  adminHint = false,
}: AddToCartButtonProps) {
  const status = useAuthStore((s) => s.status);
  const user = useAuthStore((s) => s.user);
  const { pathname, search, hash } = useLocation();
  const navigate = useNavigate();
  const remember = usePendingCartAddStore((s) => s.remember);
  const add = useAddToCart();
  const { t } = useT();

  if (status === 'authenticated' && !hasRole(user, 'Customer')) {
    return adminHint ? (
      <p className="text-sm text-muted-foreground">{t('cart.adminNoCart')}</p>
    ) : null;
  }

  const onClick = () => {
    if (status === 'anonymous') {
      const from = `${pathname}${search}${hash}`;
      remember({ product, quantity: 1, returnTo: from });
      const state: AuthRedirectState = { from };
      void navigate('/login', { state });
      return;
    }
    add.mutate({ product, quantity: 1 });
  };

  return (
    <Button
      type="button"
      size={size}
      className={cn(className)}
      // Nhãn bắt đầu bằng đúng chữ hiển thị (WCAG 2.5.3 "label in name"), thêm tên sản phẩm phía sau.
      aria-label={nameInLabel ? t('cart.addNamed', { name: product.name }) : undefined}
      disabled={status === 'unknown' || add.isPending}
      onClick={onClick}
    >
      <ShoppingCart aria-hidden="true" />
      {t('cart.add')}
    </Button>
  );
}
