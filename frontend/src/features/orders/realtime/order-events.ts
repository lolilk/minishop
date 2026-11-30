import type { QueryClient } from '@tanstack/react-query';
import { toast } from 'sonner';
import { z } from 'zod';
import { shortOrderId } from '@/features/orders/order-format';
import { OrderStatus, type MyOrderDetailDto } from '@/shared/api/generated/model';
import { translate } from '@/shared/i18n';
import { qk } from '@/shared/lib/query-keys';

/** Hub SignalR của đơn hàng (cùng origin: dev qua proxy Vite, prod qua nginx — cả hai bật WebSocket upgrade). */
export const ORDER_HUB_URL = '/api/v1/hubs/orders';

/** Tên method server gọi xuống client khi một đơn của khách đổi trạng thái. */
export const ORDER_STATUS_CHANGED = 'OrderStatusChanged';

/**
 * Payload `OrderStatusChanged` (hợp đồng N8). SignalR không nằm trong OpenAPI nên orval không sinh type này;
 * kiểu suy ra từ schema, còn `status` dùng enum `OrderStatus` do orval sinh (một nguồn duy nhất).
 * Kiểm ở runtime vì dữ liệu đi qua WebSocket không được TypeScript bảo đảm.
 */
export const orderStatusChangedSchema = z.object({
  orderId: z.guid(),
  status: z.enum(OrderStatus),
  occurredAt: z.iso.datetime({ offset: true, local: true }),
});

export type OrderStatusChangedEvent = z.infer<typeof orderStatusChangedSchema>;

/**
 * Xử lý một sự kiện từ hub: payload sai → bỏ qua (không throw — lỗi trong handler SignalR chỉ bị log, nhưng
 * không có lý do gì để làm phiền người dùng). Payload đúng → làm mới mọi query đơn của khách và báo bằng toast.
 *
 * Không toast khi cache chi tiết đã có đúng trạng thái đó — trường hợp chính khách vừa huỷ ở tab này
 * (màn chi tiết đã `setQueryData` + toast "Đã huỷ đơn hàng.").
 */
export function handleOrderStatusChanged(queryClient: QueryClient, payload: unknown): void {
  const parsed = orderStatusChangedSchema.safeParse(payload);
  if (!parsed.success) {
    if (import.meta.env.DEV) console.warn('Bỏ qua OrderStatusChanged sai định dạng', parsed.error);
    return;
  }
  const { orderId, status } = parsed.data;
  const cached = queryClient.getQueryData<MyOrderDetailDto>(qk.myOrders.detail(orderId));
  void queryClient.invalidateQueries({ queryKey: qk.myOrders.all });
  if (cached?.status === status) return;
  const title = translate('realtime.orderStatus', {
    code: shortOrderId(orderId),
    status: translate(`orderStatus.${status}`),
  });
  toast.info(title, {
    id: `order-status-${orderId}-${status}`,
    description: translate('realtime.orderStatusDescription'),
  });
}
