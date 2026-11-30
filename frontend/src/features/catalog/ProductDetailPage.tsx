import { useQuery } from '@tanstack/react-query';
import { ArrowLeft } from 'lucide-react';
import { Link, useLocation, useParams } from 'react-router';
import { problemStatus } from '@/shared/api/problem';
import { Button } from '@/shared/components/ui/button';
import { Skeleton } from '@/shared/components/ui/skeleton';
import { formatVnd } from '@/shared/lib/format';
import { ProductImage } from '@/shared/components/product-image';
import { ErrorPanel } from '@/shared/components/status-panels';
import { AddToCartButton } from '@/features/cart';
import { isUuid } from '@/features/catalog/product-filter';
import { productDetailQueryOptions } from '@/features/catalog/queries';
import { useT } from '@/shared/i18n';
import { useDocumentTitle } from '@/shared/lib/use-document-title';

/** `state.listSearch` do thẻ sản phẩm gửi sang — dữ liệu chưa tin cậy, chỉ nhận chuỗi `?…`. */
function backToListHref(state: unknown): string {
  if (typeof state === 'object' && state !== null && 'listSearch' in state) {
    const { listSearch } = state;
    if (typeof listSearch === 'string' && /^\?[^#]*$/u.test(listSearch)) return `/${listSearch}`;
  }
  return '/';
}

function BackLink({ to }: { to: string }) {
  const { t } = useT();
  return (
    <Link
      to={to}
      className="inline-flex w-fit items-center gap-1 rounded text-sm text-muted-foreground hover:text-foreground focus-visible:ring-3 focus-visible:ring-ring/50 focus-visible:outline-none"
    >
      <ArrowLeft aria-hidden="true" className="size-4" />
      {t('catalog.backToList')}
    </Link>
  );
}

function ProductNotFound() {
  const { t } = useT();
  return (
    <section className="flex flex-col items-center gap-4 py-16 text-center">
      <h1 className="text-2xl font-semibold">{t('catalog.notFound')}</h1>
      <p className="text-muted-foreground">{t('catalog.notFoundDescription')}</p>
      <Button asChild>
        <Link to="/">{t('catalog.browseOthers')}</Link>
      </Button>
    </section>
  );
}

function ProductDetailSkeleton() {
  return (
    <div
      aria-hidden="true"
      data-testid="product-detail-skeleton"
      className="grid gap-8 md:grid-cols-2"
    >
      <Skeleton className="aspect-[4/3] w-full rounded-lg" />
      <div className="flex flex-col gap-4">
        <Skeleton className="h-4 w-1/4" />
        <Skeleton className="h-8 w-3/4" />
        <Skeleton className="h-7 w-1/3" />
        <Skeleton className="h-20 w-full" />
        <Skeleton className="h-10 w-40" />
      </div>
    </div>
  );
}

/** Màn 2 — Chi tiết sản phẩm (F4). Id không hợp lệ / 404 (không có, ẩn, đã xoá) → "Không tìm thấy sản phẩm". */
export function Component() {
  const { id = '' } = useParams();
  const { t, locale } = useT();
  const location = useLocation();
  const validId = isUuid(id);
  const product = useQuery({ ...productDetailQueryOptions(id), enabled: validId });
  const backHref = backToListHref(location.state);
  const notFound = !validId || problemStatus(product.error) === 404;
  useDocumentTitle(
    notFound ? t('catalog.notFound') : (product.data?.name ?? t('catalog.detailTitle')),
  );

  if (notFound) return <ProductNotFound />;

  let content;
  if (product.isPending) {
    content = (
      <>
        <p role="status" className="sr-only">
          {t('catalog.loadingProduct')}
        </p>
        <ProductDetailSkeleton />
      </>
    );
  } else if (product.isError) {
    content = (
      <ErrorPanel
        title={t('catalog.detailError')}
        retrying={product.isFetching}
        onRetry={() => {
          void product.refetch();
        }}
      />
    );
  } else {
    const p = product.data;
    content = (
      <article className="grid gap-8 md:grid-cols-2">
        <ProductImage src={p.imageUrl} productName={p.name} width={800} height={600} priority />
        <div className="flex flex-col gap-4">
          <p className="text-sm text-muted-foreground">{p.categoryName}</p>
          <h1 className="text-2xl font-semibold md:text-3xl">{p.name}</h1>
          <p className="text-2xl font-bold tabular-nums">{formatVnd(p.price, locale)}</p>
          {p.description ? (
            <div>
              <h2 className="sr-only">{t('catalog.description')}</h2>
              <p className="whitespace-pre-line text-muted-foreground">{p.description}</p>
            </div>
          ) : (
            <p className="text-muted-foreground italic">{t('catalog.noDescription')}</p>
          )}
          <AddToCartButton product={p} size="lg" className="h-11 w-fit px-5" adminHint />
        </div>
      </article>
    );
  }

  return (
    <div className="flex flex-col gap-6">
      <BackLink to={backHref} />
      {content}
    </div>
  );
}
