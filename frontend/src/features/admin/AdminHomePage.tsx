import { Link } from 'react-router';
import { useT } from '@/shared/i18n';
import { useDocumentTitle } from '@/shared/lib/use-document-title';

/** Trang đầu khu quản trị: lối vào các màn quản lý. */
export function Component() {
  const { t } = useT();
  useDocumentTitle(t('admin.home.title'));
  return (
    <section className="flex flex-col gap-4">
      <h1 className="text-2xl font-semibold">{t('admin.home.title')}</h1>
      <p className="text-muted-foreground">{t('admin.home.intro')}</p>
      <ul className="grid gap-3 sm:grid-cols-2">
        <li>
          <Link
            to="/admin/categories"
            className="flex flex-col gap-1 rounded-xl border p-4 outline-none hover:bg-muted focus-visible:ring-3 focus-visible:ring-ring/50"
          >
            <span className="font-medium">{t('admin.nav.categories')}</span>
            <span className="text-sm text-muted-foreground">{t('admin.home.categoriesHint')}</span>
          </Link>
        </li>
        <li>
          <Link
            to="/admin/products"
            className="flex flex-col gap-1 rounded-xl border p-4 outline-none hover:bg-muted focus-visible:ring-3 focus-visible:ring-ring/50"
          >
            <span className="font-medium">{t('admin.nav.products')}</span>
            <span className="text-sm text-muted-foreground">{t('admin.home.productsHint')}</span>
          </Link>
        </li>
        <li>
          <Link
            to="/admin/orders"
            className="flex flex-col gap-1 rounded-xl border p-4 outline-none hover:bg-muted focus-visible:ring-3 focus-visible:ring-ring/50"
          >
            <span className="font-medium">{t('admin.nav.orders')}</span>
            <span className="text-sm text-muted-foreground">{t('admin.home.ordersHint')}</span>
          </Link>
        </li>
        <li>
          <Link
            to="/admin/stats"
            className="flex flex-col gap-1 rounded-xl border p-4 outline-none hover:bg-muted focus-visible:ring-3 focus-visible:ring-ring/50"
          >
            <span className="font-medium">{t('admin.nav.stats')}</span>
            <span className="text-sm text-muted-foreground">{t('admin.home.statsHint')}</span>
          </Link>
        </li>
      </ul>
    </section>
  );
}
