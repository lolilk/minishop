// Public API của feature `auth`. Chỉ export ra ngoài qua file này.
// Lõi phiên (store, refresh, đồng bộ tab) nằm ở `@/shared/auth` vì `shared/api/http` cũng cần.
// Màn Đăng nhập / Đăng ký được nạp lazy theo đường dẫn module (`@/features/auth/LoginPage`).
export { hasRole, logout, startSession, useAuthStore } from '@/shared/auth';
export { AuthNav } from '@/features/auth/AuthNav';
export { RequireAuth } from '@/features/auth/RequireAuth';
export { RequireRole } from '@/features/auth/RequireRole';
export { isSafeInternalPath, type AuthRedirectState } from '@/features/auth/return-to';
