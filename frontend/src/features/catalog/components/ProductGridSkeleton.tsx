import { Skeleton } from '@/shared/components/ui/skeleton';
import { PAGE_SIZE } from '@/features/catalog/product-filter';
import { GRID_CLASS } from '@/features/catalog/components/grid';

/** Skeleton cùng bố cục với lưới thật (ảnh 4:3, danh mục, tên, giá) để không nhảy layout. */
export function ProductGridSkeleton() {
  return (
    <ul aria-hidden="true" data-testid="product-grid-skeleton" className={GRID_CLASS}>
      {Array.from({ length: PAGE_SIZE }, (_, i) => (
        <li key={i} className="flex flex-col gap-2 rounded-xl border p-3">
          <Skeleton className="aspect-[4/3] w-full rounded-lg" />
          <Skeleton className="h-3 w-1/3" />
          <Skeleton className="h-5 w-4/5" />
          <Skeleton className="h-5 w-1/3" />
        </li>
      ))}
    </ul>
  );
}
