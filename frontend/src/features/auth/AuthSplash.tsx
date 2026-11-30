import { useT } from '@/shared/i18n';

/**
 * Hiển thị khi đang khôi phục phiên lúc tải trang (`status === 'unknown'`).
 * Không chuyển hướng trong lúc này: cookie refresh có thể vẫn còn hạn.
 */
export function AuthSplash() {
  const { t } = useT();
  return (
    <div role="status" aria-live="polite" className="flex flex-col gap-3 py-16">
      <span className="sr-only">{t('auth.checkingSession')}</span>
      <div aria-hidden="true" className="h-8 w-1/3 animate-pulse rounded-md bg-muted" />
      <div aria-hidden="true" className="h-4 w-2/3 animate-pulse rounded-md bg-muted" />
      <div aria-hidden="true" className="h-4 w-1/2 animate-pulse rounded-md bg-muted" />
    </div>
  );
}
