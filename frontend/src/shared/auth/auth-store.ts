import { create } from 'zustand';
import type { AuthTokenResponse, AuthUserResponse } from '@/shared/api/generated/model';

/**
 * - `unknown`: đang khôi phục phiên lúc tải trang (chưa biết) — UI hiện splash/skeleton, KHÔNG chuyển sang /login.
 * - `authenticated`: có access token trong bộ nhớ.
 * - `anonymous`: chưa đăng nhập / phiên đã hết.
 */
export type AuthStatus = 'unknown' | 'authenticated' | 'anonymous';

export interface AuthState {
  accessToken: string | null;
  user: AuthUserResponse | null;
  status: AuthStatus;
  /** Lưu phiên từ response login/refresh. */
  setSession: (session: AuthTokenResponse) => void;
  /** Xoá phiên khỏi bộ nhớ (token + user) và chuyển sang `anonymous`. */
  clear: () => void;
}

/**
 * Store phiên đăng nhập. Access token CHỈ nằm trong bộ nhớ (không persist,
 * không localStorage/sessionStorage) — refresh token nằm trong cookie HttpOnly do server đặt.
 * Không đặt dữ liệu server khác (giỏ, đơn…) vào đây: dùng TanStack Query.
 */
export const useAuthStore = create<AuthState>()((set) => ({
  accessToken: null,
  user: null,
  status: 'unknown',
  setSession: (session) => {
    set({ accessToken: session.accessToken, user: session.user, status: 'authenticated' });
  },
  clear: () => {
    set({ accessToken: null, user: null, status: 'anonymous' });
  },
}));

/** Người dùng hiện tại có role đã cho không (chỉ phục vụ UI — server vẫn kiểm tra quyền). */
export function hasRole(user: AuthUserResponse | null, role: string): boolean {
  return user?.roles.includes(role) ?? false;
}
