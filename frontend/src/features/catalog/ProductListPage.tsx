import { useQuery } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { Link, useSearchParams } from 'react-router';
import { Button } from '@/shared/components/ui/button';
import { cn } from '@/shared/lib/utils';
import { ProductCard } from '@/features/catalog/components/ProductCard';
import { ProductFilters } from '@/features/catalog/components/ProductFilters';
import { ProductGridSkeleton } from '@/features/catalog/components/ProductGridSkeleton';
import { Pagination } from '@/shared/components/pagination';
import { EmptyPanel, ErrorPanel } from '@/shared/components/status-panels';
import { GRID_CLASS } from '@/features/catalog/components/grid';
import {
  hasActiveFilter,
  parseProductFilter,
  toListProductsParams,
  toSearchParams,
  type ProductListFilter,
} from '@/features/catalog/product-filter';
import { productListQueryOptions } from '@/features/catalog/queries';
import { useT } from '@/shared/i18n';
import { useDocumentTitle } from '@/shared/lib/use-document-title';

function searchString(filter: ProductListFilter): string {
  const query = toSearchParams(filter).toString();
  return query === '' ? '' : `?${query}`;
}

/** Màn 1 — Trang chủ / danh sách sản phẩm (F1–F3). Bộ lọc, trang, sắp xếp nằm trên URL. */
export function Component() {
  const { t } = useT();
  useDocumentTitle(t('catalog.title'));
  const [searchParams, setSearchParams] = useSearchParams();
  const filter = parseProductFilter(searchParams);
  const listSearch = searchString(filter);
  const products = useQuery(productListQueryOptions(toListProductsParams(filter)));

  /** Đổi tìm kiếm/lọc/sắp xếp → về trang 1, thêm một mục lịch sử (back quay lại bộ lọc trước). */
  const updateFilter = (patch: Partial<Omit<ProductListFilter, 'page'>>) => {
    setSearchParams(toSearchParams({ ...filter, ...patch, page: 1 }));
  };
  const clearFilters = () => {
    setSearchParams(toSearchParams({ page: 1, sort: filter.sort }));
  };
  const hrefFor = (page: number) => ({ search: searchString({ ...filter, page }) });

  const data = products.data;
  const totalPages = data ? (data.totalPages ?? Math.ceil(data.totalCount / data.pageSize)) : 0;

  let statusText = '';
  if (products.isPending) statusText = t('catalog.loadingProducts');
  else if (data) {
    if (data.totalCount === 0) statusText = t('catalog.foundNone');
    else if (totalPages > 1) {
      statusText = t('catalog.foundWithPage', {
        count: data.totalCount,
        page: filter.page,
        totalPages,
      });
    } else statusText = t('catalog.found', { count: data.totalCount });
  }

  let content: ReactNode;
  if (products.isPending) {
    content = <ProductGridSkeleton />;
  } else if (products.isError) {
    content = (
      <ErrorPanel
        title={t('catalog.listError')}
        retrying={products.isFetching}
        onRetry={() => {
          void products.refetch();
        }}
      />
    );
  } else if (products.data.totalCount === 0) {
    content = hasActiveFilter(filter) ? (
      <EmptyPanel
        title={t('catalog.noMatch')}
        description={
          filter.search === undefined
            ? t('catalog.categoryEmpty')
            : t('catalog.noMatchSearch', { search: filter.search })
        }
        action={<Button onClick={clearFilters}>{t('catalog.clearFilters')}</Button>}
      />
    ) : (
      <EmptyPanel title={t('catalog.empty')} description={t('catalog.emptyHint')} />
    );
  } else if (products.data.items.length === 0) {
    // Trang vượt quá dữ liệu (link cũ, sửa URL tay): server trả 200 rỗng → gợi ý về trang cuối.
    content = (
      <EmptyPanel
        title={t('catalog.pageEmpty')}
        action={
          <Button asChild>
            <Link to={hrefFor(Math.max(totalPages, 1))}>{t('catalog.lastPage')}</Link>
          </Button>
        }
      />
    );
  } else {
    content = (
      <>
        <ul
          aria-label={t('catalog.listLabel')}
          aria-busy={products.isPlaceholderData}
          className={cn(GRID_CLASS, products.isPlaceholderData && 'opacity-60 transition-opacity')}
        >
          {products.data.items.map((product, index) => (
            <li key={product.id} className="flex">
              <ProductCard
                product={product}
                listSearch={listSearch}
                priority={index === 0 && filter.page === 1}
              />
            </li>
          ))}
        </ul>
        <Pagination page={filter.page} totalPages={totalPages} hrefFor={hrefFor} />
      </>
    );
  }

  return (
    <section className="flex flex-col gap-6" aria-labelledby="product-list-heading">
      <h1 id="product-list-heading" className="text-2xl font-semibold">
        {t('catalog.title')}
      </h1>
      <ProductFilters filter={filter} onChange={updateFilter} />
      <p role="status" className="text-sm text-muted-foreground">
        {statusText}
      </p>
      {content}
    </section>
  );
}
