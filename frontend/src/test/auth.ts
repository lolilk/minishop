import type { AuthTokenResponse } from '@/shared/api/generated/model';
import { AUTH_CHANNEL_NAME, closeAuthChannel, type AuthMessage } from '@/shared/auth/auth-channel';
import { useAuthStore } from '@/shared/auth/auth-store';

/** Response login/refresh giả với access token cho trước. */
export function fakeSession(accessToken: string): AuthTokenResponse {
  return {
    accessToken,
    tokenType: 'Bearer',
    expiresAt: '2030-01-01T00:00:00Z',
    user: {
      id: '0b0f6a3e-4d2a-4a59-9a43-6c1f1c2b9a01',
      email: 'khach@minishop.local',
      fullName: 'Khách Test',
      roles: ['Customer'],
    },
  };
}

/** Response login/refresh giả của quản trị viên. */
export function fakeAdminSession(accessToken: string): AuthTokenResponse {
  const session = fakeSession(accessToken);
  return {
    ...session,
    user: {
      ...session.user,
      email: 'admin@minishop.local',
      fullName: 'Quản trị Test',
      roles: ['Admin'],
    },
  };
}

/** Đưa store về trạng thái lúc vừa tải trang. */
export function resetAuthStore(): void {
  useAuthStore.setState({ accessToken: null, user: null, status: 'unknown' });
  closeAuthChannel();
}

/**
 * Mở một kênh BroadcastChannel đóng vai "tab khác": ghi lại tin nhận được và cho phép gửi tin.
 * Nhớ gọi `close()` cuối test.
 */
export function openOtherTab() {
  const channel = new BroadcastChannel(AUTH_CHANNEL_NAME);
  const received: unknown[] = [];
  channel.addEventListener('message', (event: MessageEvent<unknown>) => {
    received.push(event.data);
  });
  return {
    received,
    post: (message: AuthMessage) => {
      channel.postMessage(message);
    },
    close: () => {
      channel.close();
    },
  };
}
