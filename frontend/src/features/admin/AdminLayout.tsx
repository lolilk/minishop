import { NavLink, Outlet } from 'react-router';
import { useT } from '@/shared/i18n';
import { cn } from '@/shared/lib/utils';

const LINKS = [
  { to: '/admin', label: 'admin.nav.overview', end: true },
  { to: '/admin/categories', label: 'admin.nav.categories', end: false },
  { to: '/admin/products', label: 'admin.nav.products', end: false },
  { to: '/admin/orders', label: 'admin.nav.orders', end: false },
  { to: '/admin/stats', label: 'admin.nav.stats', end: false },
] as const;

/** Khung khu quản trị: thanh điều hướng con + trang hiện tại. Đặt bên trong `RequireRole("Admin")`. */
export function AdminLayout() {
  const { t } = useT();
  return (
    <div className="flex flex-col gap-6">
      <nav aria-label={t('nav.admin')} className="border-b">
        <ul className="-mb-px flex flex-wrap gap-1">
          {LINKS.map((link) => (
            <li key={link.to}>
              <NavLink
                to={link.to}
                end={link.end}
                className={({ isActive }) =>
                  cn(
                    'inline-flex h-10 items-center border-b-2 px-3 text-sm font-medium outline-none focus-visible:ring-3 focus-visible:ring-ring/50',
                    isActive
                      ? 'border-primary text-foreground'
                      : 'border-transparent text-muted-foreground hover:text-foreground',
                  )
                }
              >
                {t(link.label)}
              </NavLink>
            </li>
          ))}
        </ul>
      </nav>
      <Outlet />
    </div>
  );
}
