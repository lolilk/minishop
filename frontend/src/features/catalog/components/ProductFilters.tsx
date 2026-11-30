import { useQuery } from '@tanstack/react-query';
import { useId } from 'react';
import { Label } from '@/shared/components/ui/label';
import { Button } from '@/shared/components/ui/button';
import { PRODUCT_SORTS, type ProductListFilter } from '@/features/catalog/product-filter';
import { categoriesQueryOptions } from '@/features/catalog/queries';
import { SearchBox } from '@/features/catalog/components/SearchBox';
import { useT } from '@/shared/i18n';

const selectClass =
  'h-9 w-full rounded-lg border border-input bg-background px-2.5 text-sm transition-colors outline-none focus-visible:border-ring focus-visible:ring-3 focus-visible:ring-ring/50 disabled:cursor-not-allowed disabled:opacity-50';

interface ProductFiltersProps {
  filter: ProductListFilter;
  onChange: (patch: Partial<Omit<ProductListFilter, 'page'>>) => void;
}

/** Tìm kiếm + lọc danh mục + sắp xếp. Mọi thay đổi đi qua `onChange` (ghi URL, về trang 1). */
export function ProductFilters({ filter, onChange }: ProductFiltersProps) {
  const categoryId = useId();
  const sortId = useId();
  const categories = useQuery(categoriesQueryOptions());
  const { t } = useT();

  return (
    <div className="grid gap-3 sm:grid-cols-[minmax(0,2fr)_minmax(0,1fr)_minmax(0,1fr)] sm:items-end">
      <SearchBox
        value={filter.search}
        onCommit={(search) => {
          onChange({ search });
        }}
      />
      <div className="flex flex-col gap-1.5">
        <Label htmlFor={categoryId}>{t('catalog.category')}</Label>
        <select
          id={categoryId}
          className={selectClass}
          value={filter.categoryId ?? ''}
          disabled={categories.isPending}
          aria-describedby={categories.isError ? `${categoryId}-error` : undefined}
          onChange={(event) => {
            const value = event.target.value;
            onChange({ categoryId: value === '' ? undefined : value });
          }}
        >
          <option value="">{t('catalog.allCategories')}</option>
          {categories.data?.map((category) => (
            <option key={category.id} value={category.id}>
              {category.name}
            </option>
          ))}
        </select>
        {categories.isError && (
          <p
            id={`${categoryId}-error`}
            className="flex items-center gap-2 text-xs text-destructive"
          >
            {t('catalog.categoriesError')}
            <Button
              type="button"
              variant="link"
              size="xs"
              onClick={() => {
                void categories.refetch();
              }}
            >
              {t('common.retry')}
            </Button>
          </p>
        )}
      </div>
      <div className="flex flex-col gap-1.5">
        <Label htmlFor={sortId}>{t('catalog.sort')}</Label>
        <select
          id={sortId}
          className={selectClass}
          value={filter.sort}
          onChange={(event) => {
            const sort = PRODUCT_SORTS.find((s) => s === event.target.value);
            if (sort !== undefined) onChange({ sort });
          }}
        >
          {PRODUCT_SORTS.map((sort) => (
            <option key={sort} value={sort}>
              {t(`catalog.sort.${sort}`)}
            </option>
          ))}
        </select>
      </div>
    </div>
  );
}
