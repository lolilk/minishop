import { ImageOff } from 'lucide-react';
import { useState } from 'react';
import { useT } from '@/shared/i18n';
import { cn } from '@/shared/lib/utils';

interface ProductImageProps {
  src: string | null | undefined;
  /** Tên sản phẩm — dùng để dựng `alt` có nghĩa. */
  productName: string;
  /** Kích thước nội tại (tỉ lệ 4:3) để trình duyệt giữ chỗ trước khi ảnh tải xong (chống CLS). */
  width: number;
  height: number;
  /** Ảnh LCP (đầu màn hình): tải ngay, ưu tiên cao thay vì lazy. */
  priority?: boolean;
  className?: string;
}

/** Ảnh sản phẩm với khung tỉ lệ cố định; chưa có ảnh hoặc ảnh lỗi → placeholder có nhãn. */
export function ProductImage({
  src,
  productName,
  width,
  height,
  priority = false,
  className,
}: ProductImageProps) {
  const { t } = useT();
  const [failedSrc, setFailedSrc] = useState<string | null>(null);
  const frame = cn('aspect-[4/3] w-full overflow-hidden rounded-lg bg-muted', className);

  if (!src || failedSrc === src) {
    return (
      <div
        role="img"
        aria-label={t('product.imageMissing', { name: productName })}
        className={cn(frame, 'flex items-center justify-center text-muted-foreground')}
      >
        <ImageOff aria-hidden="true" className="size-10" />
      </div>
    );
  }

  return (
    <img
      src={src}
      alt={t('product.imageAlt', { name: productName })}
      width={width}
      height={height}
      loading={priority ? 'eager' : 'lazy'}
      decoding="async"
      fetchPriority={priority ? 'high' : 'auto'}
      onError={() => {
        setFailedSrc(src);
      }}
      className={cn(frame, 'object-cover')}
    />
  );
}
