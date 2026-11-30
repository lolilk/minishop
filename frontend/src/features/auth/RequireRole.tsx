import { Link, Navigate, Outlet } from 'react-router';
import { AuthSplash } from '@/features/auth/AuthSplash';
import type { AuthRedirectState } from '@/features/auth/return-to';
import { useCurrentPath } from '@/features/auth/use-current-path';
import { hasRole, useAuthStore } from '@/shared/auth';
import { Button } from '@/shared/components/ui/button';
import { useT } from '@/shared/i18n';
import { useDocumentTitle } from '@/shared/lib/use-document-title';

interface RequireRoleProps {
  requiredRole: 'Admin' | 'Customer';
}

/**
 * Route layout chỉ cho người có role cho trước. Chưa đăng nhập → /login (như RequireAuth);
 * đã đăng nhập nhưng thiếu role → thông báo 403. Chỉ phục vụ UX: API `/admin/*` vẫn trả 403.
 */
export function RequireRole({ requiredRole }: RequireRoleProps) {
  const status = useAuthStore((s) => s.status);
  const user = useAuthStore((s) => s.user);
  const from = useCurrentPath();

  if (status === 'unknown') return <AuthSplash />;
  if (status === 'anonymous') {
    const state: AuthRedirectState = { from };
    return <Navigate to="/login" replace state={state} />;
  }
  if (!hasRole(user, requiredRole)) return <Forbidden />;
  return <Outlet />;
}

function Forbidden() {
  const { t } = useT();
  useDocumentTitle(t('forbidden.title'));

  return (
    <section className="flex flex-col items-center gap-4 py-16 text-center">
      <p className="text-6xl font-bold text-muted-foreground tabular-nums">403</p>
      <h1 className="text-2xl font-semibold">{t('forbidden.heading')}</h1>
      <p className="text-muted-foreground">{t('forbidden.adminOnly')}</p>
      <Button asChild>
        <Link to="/">{t('common.backHome')}</Link>
      </Button>
    </section>
  );
}
