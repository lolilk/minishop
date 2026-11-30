// Public API phiên đăng nhập phía client (token chỉ trong bộ nhớ).
export { hasRole, useAuthStore, type AuthState, type AuthStatus } from '@/shared/auth/auth-store';
export {
  listenForCrossTabLogout,
  logout,
  restoreSession,
  startSession,
} from '@/shared/auth/session';
export { useAuthSession } from '@/shared/auth/use-auth-session';
