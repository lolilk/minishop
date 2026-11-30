import { Button } from '@/shared/components/ui/button';
import { useT } from '@/shared/i18n';
import { browser } from '@/shared/lib/browser';
import { useDocumentTitle } from '@/shared/lib/use-document-title';

/**
 * errorElement của router: lỗi khi nạp chunk lazy (vd. bản deploy mới đã thay tên file) hoặc lỗi loader.
 * "Thử lại" tải lại cả trang để lấy index.html + chunk mới; không hiển thị error.message thô.
 */
export function RouteError() {
  const { t } = useT();
  useDocumentTitle(t('error.routeTitle'));

  return (
    <main
      id="main-content"
      role="alert"
      className="mx-auto flex max-w-md flex-col items-center gap-4 px-4 py-16 text-center"
    >
      <h1 className="text-2xl font-semibold">{t('error.title')}</h1>
      <p className="text-muted-foreground">{t('error.routeHint')}</p>
      <div className="flex flex-wrap justify-center gap-2">
        <Button
          onClick={() => {
            browser.reload();
          }}
        >
          {t('common.retry')}
        </Button>
        <Button asChild variant="outline">
          <a href="/">{t('common.backHome')}</a>
        </Button>
      </div>
    </main>
  );
}
