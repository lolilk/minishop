import { ImageOff } from 'lucide-react';
import { useEffect, useRef, useState } from 'react';
import { describedBy } from '@/features/admin/components/aria';
import { FieldError } from '@/features/admin/components/FieldError';
import { ACCEPTED_IMAGE_TYPES, validateImageFile } from '@/features/admin/products/image-file';
import { Button } from '@/shared/components/ui/button';
import { Label } from '@/shared/components/ui/label';
import { useT } from '@/shared/i18n';
import { cn } from '@/shared/lib/utils';

interface ImageUploadProps {
  id: string;
  productName: string;
  /** Ảnh đang lưu trên server (sửa sản phẩm); null/undefined → chưa có ảnh. */
  currentImageUrl?: string | null | undefined;
  /** Lỗi hiển thị dưới ô (từ kiểm tra client hoặc 400 `errors.file` của server). */
  error?: string | undefined;
  disabled?: boolean;
  /** File hợp lệ vừa chọn, hoặc null khi bỏ chọn / chọn file không hợp lệ. */
  onFileChange: (file: File | null) => void;
  /** Báo lỗi kiểm tra client (undefined = hết lỗi). */
  onErrorChange: (message: string | undefined) => void;
}

/**
 * Chọn 1 ảnh sản phẩm có xem trước. Preview bằng `URL.createObjectURL` (tạo trong handler, thu hồi khi
 * đổi file/bỏ chọn/unmount để không rò bộ nhớ). Kiểm tra loại + dung lượng ở client chỉ để báo sớm;
 * file được gửi bằng `FormData` (field `file`) và server kiểm thật bằng magic bytes.
 */
export function ImageUpload({
  id,
  productName,
  currentImageUrl,
  error,
  disabled = false,
  onFileChange,
  onErrorChange,
}: ImageUploadProps) {
  const [preview, setPreview] = useState<{ url: string; name: string } | null>(null);
  const localInput = useRef<HTMLInputElement | null>(null);
  const { t } = useT();
  const subject = productName || t('admin.image.fallbackName');

  useEffect(() => {
    if (!preview) return undefined;
    const url = preview.url;
    return () => {
      URL.revokeObjectURL(url);
    };
  }, [preview]);

  const clearInput = () => {
    if (localInput.current) localInput.current.value = '';
  };

  const select = (file: File | undefined) => {
    if (!file) {
      setPreview(null);
      onFileChange(null);
      return;
    }
    const problem = validateImageFile(file);
    if (problem) {
      setPreview(null);
      clearInput(); // chọn lại đúng file đó vẫn phát sự kiện change
      onFileChange(null);
      onErrorChange(problem);
      return;
    }
    setPreview({ url: URL.createObjectURL(file), name: file.name });
    onErrorChange(undefined);
    onFileChange(file);
  };

  const hintId = `${id}-hint`;
  const errorId = `${id}-error`;

  let image;
  if (preview) {
    image = (
      <img
        src={preview.url}
        alt={t('admin.image.previewAlt', { name: subject })}
        width={160}
        height={120}
        className="aspect-[4/3] w-40 rounded-lg object-cover"
      />
    );
  } else if (currentImageUrl) {
    image = (
      <img
        src={currentImageUrl}
        alt={t('admin.image.currentAlt', { name: subject })}
        width={160}
        height={120}
        className="aspect-[4/3] w-40 rounded-lg bg-muted object-cover"
      />
    );
  } else {
    image = (
      <div
        role="img"
        aria-label={t('admin.image.none')}
        className="flex aspect-[4/3] w-40 items-center justify-center rounded-lg bg-muted text-muted-foreground"
      >
        <ImageOff aria-hidden="true" className="size-8" />
      </div>
    );
  }

  return (
    <div className="flex flex-col gap-1.5">
      <Label htmlFor={id}>{t('admin.image.label')}</Label>
      <div className="flex flex-wrap items-start gap-3">
        {image}
        <div className="flex min-w-0 flex-1 flex-col gap-2">
          <input
            ref={localInput}
            id={id}
            type="file"
            accept={ACCEPTED_IMAGE_TYPES.join(',')}
            disabled={disabled}
            aria-invalid={error ? true : undefined}
            aria-describedby={describedBy(hintId, error && errorId)}
            onChange={(e) => {
              select(e.target.files?.[0]);
            }}
            className={cn(
              'block w-full text-sm file:mr-3 file:h-8 file:rounded-lg file:border file:border-border file:bg-background file:px-3 file:text-sm file:font-medium',
              'rounded-lg outline-none focus-visible:ring-3 focus-visible:ring-ring/50 aria-invalid:text-destructive',
            )}
          />
          {preview && (
            <Button
              type="button"
              variant="ghost"
              size="sm"
              className="self-start"
              disabled={disabled}
              onClick={() => {
                clearInput();
                select(undefined);
              }}
            >
              {t('admin.image.clear')}
            </Button>
          )}
          <p id={hintId} className="text-xs text-muted-foreground">
            {preview ? t('admin.image.selected', { name: preview.name }) : ''}
            {t('admin.image.hint')}
          </p>
          <FieldError id={errorId} message={error} />
        </div>
      </div>
    </div>
  );
}
