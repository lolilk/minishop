import type { QueryClient } from '@tanstack/react-query';
import { useEffect } from 'react';
import { hasRole, useAuthStore } from '@/shared/auth';

/**
 * Realtime trạng thái đơn (N8): khi khách (Customer) đăng nhập thì mở kết nối SignalR, nhận `OrderStatusChanged`
 * → toast + làm mới `qk.myOrders.all`. Gọi 1 lần ở `AppProviders` (cạnh `useAuthSession`).
 *
 * - Effect phụ thuộc vào **id khách**, không phụ thuộc token: refresh xoay vòng token không làm đứt kết nối
 *   (token mới được đọc qua `accessTokenFactory` ở lần kết nối sau). Đăng xuất / tab khác đăng xuất / đổi tài
 *   khoản → id đổi → cleanup đóng kết nối cũ (và mở kết nối mới cho khách mới). Admin không kết nối.
 * - Code realtime (SignalR ~14 KB gzip + Zod) nạp bằng `import()` → chunk riêng, chỉ tải khi khách đăng nhập.
 *   Cleanup có thể chạy trước khi chunk tải xong (StrictMode: effect → cleanup → effect) → cờ `cancelled`
 *   chặn việc mở kết nối "mồ côi" không ai đóng.
 */
export function useOrderStatusRealtime(queryClient: QueryClient): void {
  const customerId = useAuthStore((s) =>
    s.status === 'authenticated' && hasRole(s.user, 'Customer') ? (s.user?.id ?? null) : null,
  );

  useEffect(() => {
    if (customerId === null) return;
    let cancelled = false;
    let stop: (() => void) | undefined;
    import('@/features/orders/realtime/start-order-realtime').then(
      ({ startOrderRealtime }) => {
        if (!cancelled) stop = startOrderRealtime(queryClient);
      },
      () => {
        // Không tải được chunk (mạng lỗi, bản deploy mới đã xoá chunk cũ): bỏ realtime, app vẫn dùng bình thường.
      },
    );
    return () => {
      cancelled = true;
      stop?.();
    };
  }, [customerId, queryClient]);
}
