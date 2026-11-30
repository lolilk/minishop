import { queryOptions, useQuery } from '@tanstack/react-query';
import { getCart } from '@/shared/api/generated';
import { hasRole, useAuthStore } from '@/shared/auth';
import { qk } from '@/shared/lib/query-keys';

export function cartQueryOptions() {
  return queryOptions({
    queryKey: qk.cart,
    queryFn: ({ signal }) => getCart(undefined, signal),
  });
}

/**
 * Chỉ khách (role `Customer`) đã đăng nhập mới có giỏ. Admin gọi API giỏ nhận 403, khách chưa đăng
 * nhập nhận 401 — UI không gọi API trong hai trường hợp đó (server vẫn là bên chặn thật).
 */
export function useIsCustomer(): boolean {
  const status = useAuthStore((s) => s.status);
  const user = useAuthStore((s) => s.user);
  return status === 'authenticated' && hasRole(user, 'Customer');
}

/** Giỏ hàng hiện tại (header badge và màn giỏ dùng chung một key → một request, cùng cache). */
export function useCartQuery() {
  const isCustomer = useIsCustomer();
  return useQuery({ ...cartQueryOptions(), enabled: isCustomer });
}
