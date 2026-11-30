/**
 * Đồng bộ phiên giữa các tab cùng origin bằng BroadcastChannel (N7).
 * Chỉ phát sự kiện, KHÔNG gửi token qua kênh.
 */
export const AUTH_CHANNEL_NAME = 'minishop-auth';

export interface AuthMessage {
  type: 'logout';
}

let channel: BroadcastChannel | null | undefined;

function getChannel(): BroadcastChannel | null {
  if (channel === undefined) {
    channel =
      typeof BroadcastChannel === 'undefined' ? null : new BroadcastChannel(AUTH_CHANNEL_NAME);
  }
  return channel;
}

function isAuthMessage(data: unknown): data is AuthMessage {
  return typeof data === 'object' && data !== null && 'type' in data && data.type === 'logout';
}

/** Báo các tab khác (tab hiện tại không nhận lại tin của chính nó). */
export function broadcastAuthMessage(message: AuthMessage): void {
  getChannel()?.postMessage(message);
}

/** Lắng nghe tin từ tab khác. Trả về hàm huỷ đăng ký. */
export function subscribeAuthMessages(listener: (message: AuthMessage) => void): () => void {
  const ch = getChannel();
  if (!ch) return () => undefined;
  const onMessage = (event: MessageEvent<unknown>) => {
    if (isAuthMessage(event.data)) listener(event.data);
  };
  ch.addEventListener('message', onMessage);
  return () => {
    ch.removeEventListener('message', onMessage);
  };
}

/** Đóng kênh (dùng khi dọn dẹp test). */
export function closeAuthChannel(): void {
  channel?.close();
  channel = undefined;
}
