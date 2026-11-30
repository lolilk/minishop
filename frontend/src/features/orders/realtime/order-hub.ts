import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr';
import { z } from 'zod';
import { ORDER_HUB_URL, ORDER_STATUS_CHANGED } from '@/features/orders/realtime/order-events';
import { refreshAccessToken } from '@/shared/api/http';
import { useAuthStore } from '@/shared/auth';

export interface OrderHubHandlers {
  /** Server gọi `OrderStatusChanged` — payload chưa kiểm (xem `handleOrderStatusChanged`). */
  onStatusChanged: (payload: unknown) => void;
  /** Kết nối lại sau khi rớt mạng: có thể đã lỡ sự kiện → nên tải lại dữ liệu. */
  onReconnected: () => void;
}

/** 0s, 2s, 5s, 10s rồi 30s mãi mãi: không bỏ cuộc (mặc định của SignalR dừng sau 4 lần ≈ 42s). */
const RETRY_DELAYS_MS = [0, 2_000, 5_000, 10_000, 30_000] as const;
const MAX_RETRY_DELAY_MS = 30_000;

export function retryDelayMs(previousRetryCount: number): number {
  return RETRY_DELAYS_MS[previousRetryCount] ?? MAX_RETRY_DELAY_MS;
}

/** Token còn dưới ngần này là coi như sắp hết hạn → refresh trước khi (re)connect. */
const EXPIRY_SKEW_MS = 30_000;
const jwtPayloadSchema = z.object({ exp: z.number() });

/** `exp` (ms) của JWT, hoặc `null` nếu không đọc được. Chỉ để quyết định refresh — server mới kiểm chữ ký. */
function jwtExpiresAtMs(token: string): number | null {
  const payload = token.split('.')[1];
  if (payload === undefined) return null;
  try {
    const json: unknown = JSON.parse(atob(payload.replace(/-/g, '+').replace(/_/g, '/')));
    const parsed = jwtPayloadSchema.safeParse(json);
    return parsed.success ? parsed.data.exp * 1000 : null;
  } catch {
    return null;
  }
}

/**
 * `accessTokenFactory` của hub: SignalR gọi hàm này MỖI lần negotiate/kết nối (kể cả khi tự reconnect),
 * nên luôn đọc token mới nhất từ store — không giữ bản sao. Với WebSocket, token đi trong query
 * `?access_token=` (trình duyệt không cho đặt header Authorization khi mở WebSocket).
 *
 * Reconnect sau khi máy ngủ/mất mạng lâu: token trong store có thể đã hết hạn (interceptor axios chỉ refresh khi
 * có request HTTP bị 401). Vì vậy token sắp hết hạn → refresh trước (single-flight, dùng chung với interceptor).
 */
export async function hubAccessToken(): Promise<string> {
  const token = useAuthStore.getState().accessToken;
  if (token === null) return '';
  const expiresAt = jwtExpiresAtMs(token);
  if (expiresAt === null || expiresAt - Date.now() > EXPIRY_SKEW_MS) return token;
  try {
    return await refreshAccessToken();
  } catch {
    // Refresh lỗi: thử với token hiện có; server trả 401 thì lần thử sau (theo retry policy) sẽ gọi lại hàm này.
    return useAuthStore.getState().accessToken ?? '';
  }
}

/**
 * Mở kết nối tới hub đơn hàng và trả về hàm đóng (hook gọi trong `useEffect`, trả hàm đóng làm cleanup).
 *
 * - Đóng trong lúc `start()` còn chạy (StrictMode chạy effect → cleanup → effect): `stop()` làm `start()` reject
 *   — đã bắt, cờ `disposed` chặn việc thử lại.
 * - Lần `start()` đầu thất bại (API chưa lên, mạng lỗi) → thử lại theo `retryDelayMs`. Sau khi đã kết nối,
 *   `withAutomaticReconnect` lo việc nối lại; nếu kết nối vẫn đóng hẳn (`onclose`) thì cũng khởi động lại.
 */
export function connectOrderHub(handlers: OrderHubHandlers): () => void {
  let disposed = false;
  let retryTimer: ReturnType<typeof setTimeout> | undefined;
  let everConnected = false;
  // Đọc qua hàm: cleanup có thể đổi cờ trong lúc `await` — TypeScript không thấy điều đó nếu đọc thẳng biến.
  const isDisposed = () => disposed;

  const connection = new HubConnectionBuilder()
    .withUrl(ORDER_HUB_URL, { accessTokenFactory: hubAccessToken })
    .withAutomaticReconnect({
      nextRetryDelayInMilliseconds: (context) => retryDelayMs(context.previousRetryCount),
    })
    .configureLogging(import.meta.env.DEV ? LogLevel.Warning : LogLevel.None)
    .build();

  function scheduleStart(attempt: number): void {
    clearTimeout(retryTimer);
    retryTimer = setTimeout(() => {
      void start(attempt);
    }, retryDelayMs(attempt));
  }

  async function start(attempt: number): Promise<void> {
    if (isDisposed()) return;
    try {
      await connection.start();
    } catch {
      if (!isDisposed()) scheduleStart(attempt + 1);
      return;
    }
    // Kết nối lại sau khi đã từng đóng hẳn (onclose) → có thể đã lỡ sự kiện.
    if (everConnected && !isDisposed()) handlers.onReconnected();
    everConnected = true;
  }

  connection.on(ORDER_STATUS_CHANGED, (payload: unknown) => {
    handlers.onStatusChanged(payload);
  });
  connection.onreconnected(() => {
    handlers.onReconnected();
  });
  connection.onclose(() => {
    if (!isDisposed()) scheduleStart(1);
  });
  void start(0);

  return () => {
    disposed = true;
    clearTimeout(retryTimer);
    void connection.stop().catch(() => {
      // Đóng kết nối không bao giờ là lỗi cần báo.
    });
  };
}
