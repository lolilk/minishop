import type { FallbackProps } from 'react-error-boundary';
import { Button } from '@/shared/components/ui/button';
import { useT } from '@/shared/i18n';
import { useDocumentTitle } from '@/shared/lib/use-document-title';

/**
 * Màn lỗi của Error Boundary (toàn app trong `AppProviders` và quanh `<Outlet />` của RootLayout).
 * Không hiển thị error.message thô cho người dùng.
 * "Về trang chủ" là `<a>` thường (không phải `<Link>`): bản toàn app nằm ngoài router, và tải lại trang
 * từ đầu là cách thoát chắc chắn nhất khi cây React đã hỏng.
 */
export function ErrorFallback({ resetErrorBoundary }: FallbackProps) {
  const { t } = useT();
  useDocumentTitle(t('error.title'));

  return (
    <div
      role="alert"
      className="mx-auto flex max-w-md flex-col items-center gap-4 px-4 py-16 text-center"
    >
      <h1 className="text-2xl font-semibold">{t('error.title')}</h1>
      <p className="text-muted-foreground">{t('error.boundaryHint')}</p>
      <div className="flex flex-wrap justify-center gap-2">
        <Button
          onClick={() => {
            resetErrorBoundary();
          }}
        >
          {t('common.retry')}
        </Button>
        <Button asChild variant="outline">
          <a href="/">{t('common.backHome')}</a>
        </Button>
      </div>
    </div>
  );
}
