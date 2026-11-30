import { Link } from 'react-router';
import { useIsCustomer } from '@/features/cart';
import { Button } from '@/shared/components/ui/button';
import { useT } from '@/shared/i18n';

/** Link "Đơn hàng của tôi" ở header — chỉ hiện cho khách (Customer) đã đăng nhập. */
export function MyOrdersNavLink() {
  const isCustomer = useIsCustomer();
  const { t } = useT();
  if (!isCustomer) return null;
  return (
    <Button asChild variant="ghost">
      <Link to="/orders">{t('orders.mine')}</Link>
    </Button>
  );
}
