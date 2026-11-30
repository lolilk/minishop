import { ChevronLeft, ChevronRight } from 'lucide-react';
import { Link, type To } from 'react-router';
import { buttonVariants } from '@/shared/components/ui/button';
import { useT } from '@/shared/i18n';
import { cn } from '@/shared/lib/utils';

interface PaginationProps {
  page: number;
  totalPages: number;
  /** Đích liên kết của một trang (giữ nguyên bộ lọc khác). */
  hrefFor: (page: number) => To;
  /** Nhãn của `<nav>` cho trình đọc màn hình (mỗi bảng/danh sách một nhãn riêng). */
  label?: string;
}

type PageItem = number | 'gap';

/** Trang đầu, trang cuối và 1 trang mỗi bên trang hiện tại; khoảng trống thay bằng "…". */
function pageItems(page: number, totalPages: number): PageItem[] {
  const pages = new Set([1, totalPages, page - 1, page, page + 1]);
  const sorted = [...pages].filter((p) => p >= 1 && p <= totalPages).sort((a, b) => a - b);
  const items: PageItem[] = [];
  let previous = 0;
  for (const p of sorted) {
    if (p - previous === 2) items.push(p - 1);
    else if (p - previous > 2) items.push('gap');
    items.push(p);
    previous = p;
  }
  return items;
}

const itemClass = cn(buttonVariants({ variant: 'outline', size: 'icon' }), 'min-w-9 tabular-nums');

/** Phân trang bằng liên kết thật (chia sẻ được, mở tab mới được, back/forward đúng). */
export function Pagination({ page, totalPages, hrefFor, label }: PaginationProps) {
  const { t } = useT();
  if (totalPages <= 1) return null;

  return (
    <nav aria-label={label ?? t('pagination.products')} className="flex justify-center">
      <ul className="flex flex-wrap items-center gap-1">
        <li>
          {page > 1 ? (
            <Link
              to={hrefFor(page - 1)}
              className={itemClass}
              aria-label={t('pagination.previous')}
            >
              <ChevronLeft aria-hidden="true" />
            </Link>
          ) : (
            <span className={cn(itemClass, 'opacity-50')} aria-hidden="true">
              <ChevronLeft />
            </span>
          )}
        </li>
        {pageItems(page, totalPages).map((item, index) =>
          typeof item === 'number' ? (
            <li key={item}>
              <Link
                to={hrefFor(item)}
                aria-label={t('pagination.page', { page: item })}
                aria-current={item === page ? 'page' : undefined}
                className={cn(
                  itemClass,
                  item === page &&
                    'border-primary bg-primary text-primary-foreground hover:bg-primary/80 hover:text-primary-foreground',
                )}
              >
                {item}
              </Link>
            </li>
          ) : (
            <li
              key={`gap-${String(index)}`}
              aria-hidden="true"
              className="px-1 text-muted-foreground"
            >
              …
            </li>
          ),
        )}
        <li>
          {page < totalPages ? (
            <Link to={hrefFor(page + 1)} className={itemClass} aria-label={t('pagination.next')}>
              <ChevronRight aria-hidden="true" />
            </Link>
          ) : (
            <span className={cn(itemClass, 'opacity-50')} aria-hidden="true">
              <ChevronRight />
            </span>
          )}
        </li>
      </ul>
    </nav>
  );
}
