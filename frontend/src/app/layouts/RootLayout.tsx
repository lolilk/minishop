import { ErrorBoundary } from 'react-error-boundary';
import { Link, Outlet, useLocation } from 'react-router';
import { ErrorFallback } from '@/app/ErrorFallback';
import { AuthNav } from '@/features/auth';
import { CartNavLink } from '@/features/cart';
import { MyOrdersNavLink } from '@/features/orders';
import { LanguageSwitcher, useT } from '@/shared/i18n';

export function RootLayout() {
  const location = useLocation();
  const { t } = useT();

  return (
    <div className="flex min-h-svh flex-col">
      <a
        href="#main-content"
        className="sr-only focus:not-sr-only focus:absolute focus:top-2 focus:left-2 focus:z-50 focus:rounded-lg focus:bg-background focus:px-3 focus:py-2 focus:font-medium focus:ring-3 focus:ring-ring focus:outline-none"
      >
        {t('nav.skipToContent')}
      </a>
      <header className="border-b">
        <nav
          aria-label={t('nav.main')}
          className="mx-auto flex max-w-6xl flex-wrap items-center justify-between gap-x-4 gap-y-2 px-4 py-3"
        >
          <Link to="/" className="text-lg font-semibold">
            MiniShop
          </Link>
          {/* flex-wrap: ở 375px khách đăng nhập có 3 mục (Đơn hàng của tôi, Giỏ, Đăng xuất) — xuống dòng thay vì tràn ngang. */}
          <div className="flex flex-wrap items-center justify-end gap-2">
            <MyOrdersNavLink />
            <CartNavLink />
            <AuthNav />
            <LanguageSwitcher />
          </div>
        </nav>
      </header>
      {/* tabIndex={-1}: skip link chuyển cả focus (không chỉ cuộn) vào nội dung chính — Tab tiếp theo bắt đầu từ đây. */}
      <main
        id="main-content"
        tabIndex={-1}
        className="mx-auto w-full max-w-6xl flex-1 px-4 py-6 outline-none"
      >
        <ErrorBoundary FallbackComponent={ErrorFallback} resetKeys={[location.pathname]}>
          <Outlet />
        </ErrorBoundary>
      </main>
    </div>
  );
}
