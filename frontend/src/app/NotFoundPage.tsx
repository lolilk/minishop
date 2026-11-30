import { Link } from 'react-router';
import { Button } from '@/shared/components/ui/button';
import { useT } from '@/shared/i18n';
import { useDocumentTitle } from '@/shared/lib/use-document-title';

export function Component() {
  const { t } = useT();
  useDocumentTitle(t('notFound.title'));

  return (
    <section className="flex flex-col items-center gap-4 py-16 text-center">
      <p className="text-6xl font-bold text-muted-foreground tabular-nums">404</p>
      <h1 className="text-2xl font-semibold">{t('notFound.title')}</h1>
      <p className="text-muted-foreground">{t('notFound.description')}</p>
      <Button asChild>
        <Link to="/">{t('common.backHome')}</Link>
      </Button>
    </section>
  );
}
