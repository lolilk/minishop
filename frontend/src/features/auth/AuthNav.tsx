import { useMutation } from '@tanstack/react-query';
import { Link, useNavigate } from 'react-router';
import { toast } from 'sonner';
import type { AuthRedirectState } from '@/features/auth/return-to';
import { useCurrentPath } from '@/features/auth/use-current-path';
import { hasRole, logout, useAuthStore } from '@/shared/auth';
import { Button } from '@/shared/components/ui/button';
import { translate, useT } from '@/shared/i18n';

const AUTH_PAGES = new Set(['/login', '/register']);

/**
 * Phần tài khoản trên header: trạng thái đăng nhập + Đăng xuất, hoặc liên kết Đăng nhập / Đăng ký.
 * Đăng xuất: `logout()` thu hồi refresh token, xoá token trong bộ nhớ, báo tab khác; khi phiên kết thúc
 * `useAuthSession` gọi `queryClient.clear()` để xoá dữ liệu của người dùng cũ.
 */
export function AuthNav() {
  const status = useAuthStore((s) => s.status);
  const user = useAuthStore((s) => s.user);
  const currentPath = useCurrentPath();
  const navigate = useNavigate();
  const { t } = useT();

  const logoutMutation = useMutation({
    mutationFn: logout,
    onSuccess: () => {
      toast.success(translate('auth.loggedOut'));
      void navigate('/', { replace: true });
    },
  });

  if (status === 'unknown') {
    // Giữ chỗ cùng kích thước để header không nhảy khi biết trạng thái.
    return <div aria-hidden="true" className="h-8 w-40 animate-pulse rounded-md bg-muted" />;
  }

  if (status === 'anonymous' || !user) {
    const pathname = currentPath.split(/[?#]/)[0] ?? '/';
    const state: AuthRedirectState | undefined = AUTH_PAGES.has(pathname)
      ? undefined
      : { from: currentPath };
    return (
      <div className="flex items-center gap-2">
        <Button asChild variant="ghost">
          <Link to="/login" state={state}>
            {t('auth.login')}
          </Link>
        </Button>
        <Button asChild>
          <Link to="/register" state={state}>
            {t('auth.register')}
          </Link>
        </Button>
      </div>
    );
  }

  // Tài khoản cũ có thể chưa có họ tên (vd. admin seed trước khi thêm cột FullName) → hiện email.
  const displayName = user.fullName.trim() || user.email;

  return (
    <div className="flex items-center gap-3">
      {hasRole(user, 'Admin') && (
        <Button asChild variant="ghost">
          <Link to="/admin">{t('nav.admin')}</Link>
        </Button>
      )}
      <span className="hidden text-sm text-muted-foreground sm:inline">
        {t('auth.greeting')} <span className="font-medium text-foreground">{displayName}</span>
      </span>
      <Button
        type="button"
        variant="outline"
        disabled={logoutMutation.isPending}
        onClick={() => {
          logoutMutation.mutate();
        }}
      >
        {logoutMutation.isPending ? t('auth.loggingOut') : t('auth.logout')}
      </Button>
    </div>
  );
}
