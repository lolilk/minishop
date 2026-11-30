import { Navigate, Outlet } from 'react-router';
import { AuthSplash } from '@/features/auth/AuthSplash';
import type { AuthRedirectState } from '@/features/auth/return-to';
import { useCurrentPath } from '@/features/auth/use-current-path';
import { useAuthStore } from '@/shared/auth';

/**
 * Route layout chỉ cho người đã đăng nhập (chỉ phục vụ UX — server vẫn kiểm tra quyền).
 * - `unknown`: đang khôi phục phiên → splash, KHÔNG chuyển hướng.
 * - `anonymous`: chuyển sang /login, ghi nhớ trang hiện tại trong `state.from`.
 */
export function RequireAuth() {
  const status = useAuthStore((s) => s.status);
  const from = useCurrentPath();

  if (status === 'unknown') return <AuthSplash />;
  if (status === 'anonymous') {
    const state: AuthRedirectState = { from };
    return <Navigate to="/login" replace state={state} />;
  }
  return <Outlet />;
}
