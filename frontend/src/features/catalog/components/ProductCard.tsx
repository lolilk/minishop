import { noop, useQueryClient } from '@tanstack/react-query';
import { Link } from 'react-router';
import type { ProductSummaryDto } from '@/shared/api/generated/model';
import { useT } from '@/shared/i18n';
import { formatVnd } from '@/shared/lib/format';
import { productDetailQueryOptions } from '@/features/catalog/queries';
import { ProductImage } from '@/shared/components/product-image';
import { AddToCartButton } from '@/features/cart';

interface ProductCardProps {
  product: ProductSummaryDto;
  /** Search của trang danh sách (vd. `?page=2&sort=price_asc`) — để nút "Quay lại" ở trang chi tiết giữ bộ lọc. */
  listSearch: string;
  priority?: boolean;
}

/**
 * Thẻ sản phẩm. Cả thẻ bấm được nhờ "stretched link" (pseudo-element phủ thẻ), nhưng tên liên kết
 * chỉ là tên sản phẩm — trình đọc màn hình không đọc lặp alt + tên.
 * Hover/focus → prefetch chi tiết, nên mở trang chi tiết gần như tức thì.
 */
export function ProductCard({ product, listSearch, priority = false }: ProductCardProps) {
  const queryClient = useQueryClient();
  const { locale } = useT();
  const prefetch = () => {
    // `query` trả cache nếu còn mới (staleTime của detail), chỉ gọi API khi cần; lỗi bỏ qua (trang chi tiết tự xử lý).
    queryClient.query(productDetailQueryOptions(product.id)).catch(noop);
  };

  return (
    <article className="group relative flex w-full flex-col gap-2 rounded-xl border bg-card p-3 transition-shadow focus-within:ring-3 focus-within:ring-ring/50 hover:shadow-md">
      <ProductImage
        src={product.imageUrl}
        productName={product.name}
        width={400}
        height={300}
        priority={priority}
      />
      <p className="text-xs text-muted-foreground">{product.categoryName}</p>
      <h2 className="line-clamp-2 text-base font-medium">
        <Link
          to={`/products/${product.id}`}
          state={{ listSearch }}
          onMouseEnter={prefetch}
          onFocus={prefetch}
          className="outline-none after:absolute after:inset-0 after:rounded-xl group-hover:underline"
        >
          {product.name}
        </Link>
      </h2>
      <p className="mt-auto font-semibold tabular-nums">{formatVnd(product.price, locale)}</p>
      {/* `relative z-10`: nằm trên lớp "stretched link" để bấm được nút thay vì mở trang chi tiết. */}
      <AddToCartButton product={product} nameInLabel className="relative z-10 w-full" />
    </article>
  );
}
