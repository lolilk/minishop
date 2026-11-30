import { AlertTriangle, Trash2 } from 'lucide-react';
import { useId } from 'react';
import { Link } from 'react-router';
import type { CartItemDto } from '@/shared/api/generated/model';
import { ProductImage } from '@/shared/components/product-image';
import { Button } from '@/shared/components/ui/button';
import { useT } from '@/shared/i18n';
import { formatVnd } from '@/shared/lib/format';
import { cn } from '@/shared/lib/utils';
import { QuantityInput } from '@/features/cart/components/QuantityInput';

interface CartLineProps {
  item: CartItemDto;
  onQuantityChange: (quantity: number) => void;
  onRemove: () => void;
}

/**
 * Một dòng giỏ hàng: ảnh, tên (liên kết tới chi tiết), đơn giá, số lượng, thành tiền, nút bỏ.
 * Dòng `unavailable` (sản phẩm đã ẩn/xoá — Quy tắc 3): cảnh báo bằng chữ (không chỉ bằng màu), không cho
 * sửa số lượng, không có liên kết (trang chi tiết sẽ 404), thành tiền gạch đi vì không tính vào tạm tính.
 */
export function CartLine({ item, onQuantityChange, onRemove }: CartLineProps) {
  const quantityId = useId();
  const warningId = useId();
  const { t, locale } = useT();

  return (
    <li
      aria-describedby={item.unavailable ? warningId : undefined}
      className={cn(
        'flex gap-3 rounded-xl border p-3 sm:gap-4',
        item.unavailable && 'border-destructive/40 bg-destructive/5',
      )}
    >
      <ProductImage
        src={item.imageUrl}
        productName={item.name}
        width={160}
        height={120}
        className={cn('w-20 shrink-0 sm:w-28', item.unavailable && 'opacity-60')}
      />
      <div className="flex min-w-0 flex-1 flex-col gap-2">
        <div className="flex flex-wrap items-start justify-between gap-x-4 gap-y-1">
          <h2 className="min-w-0 text-base font-medium break-words">
            {item.unavailable ? (
              item.name
            ) : (
              <Link
                to={`/products/${item.productId}`}
                className="rounded hover:underline focus-visible:ring-3 focus-visible:ring-ring/50 focus-visible:outline-none"
              >
                {item.name}
              </Link>
            )}
          </h2>
          <p className="text-sm text-muted-foreground tabular-nums">
            <span className="sr-only">{t('cart.unitPriceLabel')}</span>
            {formatVnd(item.unitPrice, locale)}
          </p>
        </div>

        {item.unavailable && (
          <p id={warningId} className="flex items-start gap-1.5 text-sm text-destructive">
            <AlertTriangle aria-hidden="true" className="mt-0.5 size-4 shrink-0" />
            {t('cart.lineUnavailable')}
          </p>
        )}

        <div className="mt-auto flex flex-wrap items-center justify-between gap-3">
          {item.unavailable ? (
            <p className="text-sm text-muted-foreground">
              {t('cart.quantityValue', { quantity: item.quantity })}
            </p>
          ) : (
            <QuantityInput
              id={quantityId}
              productName={item.name}
              value={item.quantity}
              onChange={onQuantityChange}
            />
          )}
          <div className="flex items-center gap-2">
            <p
              className={cn(
                'font-semibold tabular-nums',
                item.unavailable && 'text-muted-foreground line-through',
              )}
            >
              <span className="sr-only">{t('cart.lineTotalLabel')}</span>
              {formatVnd(item.lineTotal, locale)}
            </p>
            <Button
              type="button"
              variant="ghost"
              size="icon-lg"
              aria-label={t('cart.removeNamed', { name: item.name })}
              onClick={onRemove}
            >
              <Trash2 aria-hidden="true" />
            </Button>
          </div>
        </div>
      </div>
    </li>
  );
}
