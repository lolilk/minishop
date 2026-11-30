import { logout as logoutRequest } from '@/shared/api/generated/auth/auth';
import type { AuthTokenResponse } from '@/shared/api/generated/model';
import { endSession, refreshAccessToken } from '@/shared/api/http';
import { subscribeAuthMessages } from '@/shared/auth/auth-channel';
import { useAuthStore } from '@/shared/auth/auth-store';
import { withRefreshLock } from '@/shared/auth/refresh-lock';

/**
 * Khôi phục phiên khi tải lại trang: gọi /auth/refresh MỘT lần (cookie HttpOnly còn hạn → có token).
 *
 * Chỉ chạy khi `status === 'unknown'`. Gọi nhiều lần (StrictMode chạy effect 2 lần, nhiều component)
 * vẫn chỉ có 1 request vì `refreshAccessToken` là single-flight.
 */
export async function restoreSession(): Promise<void> {
  if (useAuthStore.getState().status !== 'unknown') return;
  try {
    await refreshAccessToken();
  } catch {
    // Không có cookie / hết hạn / lỗi mạng: coi như khách. Không báo tab khác — tab này chưa từng có phiên.
    if (useAuthStore.getState().status === 'unknown') useAuthStore.getState().clear();
  }
}

/** Bắt đầu phiên sau khi đăng nhập thành công (dùng với `useLogin` ở màn Đăng nhập). */
export function startSession(session: AuthTokenResponse): void {
  useAuthStore.getState().setSession(session);
}

/**
 * Đăng xuất: thu hồi refresh token trên server (luôn 204), xoá phiên trong bộ nhớ, báo các tab khác.
 * Lỗi mạng khi gọi logout không giữ người dùng ở trạng thái đăng nhập. Bọc khoá refresh để không
 * chạy chồng với một lần xoay vòng token ở tab khác.
 */
export async function logout(): Promise<void> {
  try {
    await withRefreshLock(() => logoutRequest());
  } catch {
    // Bỏ qua: phía client vẫn phải xoá phiên.
  } finally {
    endSession();
  }
}

/**
 * Nghe tin đăng xuất từ tab khác → xoá phiên ở tab này (không phát lại để tránh vòng lặp).
 * Trả về hàm huỷ đăng ký.
 */
export function listenForCrossTabLogout(): () => void {
  return subscribeAuthMessages(() => {
    useAuthStore.getState().clear();
  });
}
