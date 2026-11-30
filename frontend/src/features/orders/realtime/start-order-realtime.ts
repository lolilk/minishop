import type { QueryClient } from '@tanstack/react-query';
import { handleOrderStatusChanged } from '@/features/orders/realtime/order-events';
import { connectOrderHub } from '@/features/orders/realtime/order-hub';
import { qk } from '@/shared/lib/query-keys';

/**
 * Điểm vào của chunk realtime (nạp bằng `import()` trong `useOrderStatusRealtime`). Mọi thứ nặng — `@microsoft/signalr`
 * và Zod — chỉ được import từ đây trở xuống, nên không vào bundle trang đầu.
 */
export function startOrderRealtime(queryClient: QueryClient): () => void {
  return connectOrderHub({
    onStatusChanged: (payload) => {
      handleOrderStatusChanged(queryClient, payload);
    },
    onReconnected: () => {
      void queryClient.invalidateQueries({ queryKey: qk.myOrders.all });
    },
  });
}
