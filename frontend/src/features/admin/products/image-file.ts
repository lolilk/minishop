import { translate } from '@/shared/i18n';

/** Khớp giới hạn server (`ProductImage`): tối đa 2 MB, chỉ JPEG/PNG/WebP. */
export const MAX_IMAGE_BYTES = 2 * 1024 * 1024;
export const ACCEPTED_IMAGE_TYPES = ['image/jpeg', 'image/png', 'image/webp'] as const;
const ACCEPTED_EXTENSIONS = /\.(jpe?g|png|webp)$/i;

/**
 * Kiểm tra trước ở client (chỉ để báo sớm, không phải lớp bảo vệ): server mới kiểm thật bằng magic bytes.
 * Trình duyệt không biết MIME (type rỗng) → xét đuôi tên file. Trả thông báo lỗi (ngôn ngữ hiện tại) hoặc undefined nếu hợp lệ.
 */
export function validateImageFile(file: File): string | undefined {
  const typeOk =
    file.type === ''
      ? ACCEPTED_EXTENSIONS.test(file.name)
      : (ACCEPTED_IMAGE_TYPES as readonly string[]).includes(file.type);
  if (!typeOk) return translate('validation.image.type');
  if (file.size === 0) return translate('validation.image.empty');
  if (file.size > MAX_IMAGE_BYTES) return translate('validation.image.tooLarge');
  return undefined;
}
