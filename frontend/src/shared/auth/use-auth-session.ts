import type { QueryClient } from '@tanstack/react-query';
import { useEffect } from 'react';
import { useAuthStore } from '@/shared/auth/auth-store';
import { listenForCrossTabLogout, restoreSession } from '@/shared/auth/session';

/**
 * Gắn vòng đời phiên vào app (gọi 1 lần ở AppProviders):
 * 1. Khôi phục phiên khi tải trang (an toàn với StrictMode: chỉ 1 request /auth/refresh).
 * 2. Nghe tin đăng xuất từ tab khác (BroadcastChannel).
 * 3. Phiên kết thúc (đăng xuất, refresh thất bại, tab khác đăng xuất) → `queryClient.clear()`
 *    để không còn dữ liệu của user cũ trong cache.
 */
export function useAuthSession(queryClient: QueryClient): void {
  useEffect(() => {
    void restoreSession();
  }, []);

  useEffect(() => listenForCrossTabLogout(), []);

  useEffect(
    () =>
      useAuthStore.subscribe((state, previous) => {
        if (previous.status === 'authenticated' && state.status !== 'authenticated') {
          queryClient.clear();
        }
      }),
    [queryClient],
  );
}
