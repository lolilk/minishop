import { z } from 'zod';
import { lazyMessage, translate } from '@/shared/i18n';

/**
 * Khớp `ProductRules` (backend): tên bắt buộc ≤ 200 (sau trim), mô tả ≤ 2000, giá là số nguyên đồng
 * > 0 và ≤ 1.000.000.000, phải chọn danh mục. Thông báo trùng văn bản của server.
 * Danh mục không tồn tại / ảnh sai định dạng do server kiểm (400 `errors.categoryId` / `errors.file`).
 */
export const PRODUCT_NAME_MAX_LENGTH = 200;
export const PRODUCT_DESCRIPTION_MAX_LENGTH = 2000;
export const PRODUCT_MAX_PRICE = 1_000_000_000;

/** Số nguyên dạng `250000` hoặc nhóm nghìn kiểu Việt Nam `250.000` (không nhận số lẻ). */
const PRICE_PATTERN = /^(\d+|\d{1,3}(\.\d{3})+)$/;

/** Đổi chuỗi giá người dùng nhập thành số đồng; không hợp lệ → undefined. */
export function parsePrice(raw: string): number | undefined {
  const text = raw.trim().replace(/\s|₫|đ$/giu, '');
  if (!PRICE_PATTERN.test(text)) return undefined;
  const value = Number(text.replaceAll('.', ''));
  return Number.isSafeInteger(value) ? value : undefined;
}

export const productSchema = z.object({
  name: z
    .string()
    .trim()
    .min(1, lazyMessage('validation.productName.required'))
    .max(
      PRODUCT_NAME_MAX_LENGTH,
      lazyMessage('validation.productName.max', { max: PRODUCT_NAME_MAX_LENGTH }),
    ),
  description: z
    .string()
    .trim()
    .max(
      PRODUCT_DESCRIPTION_MAX_LENGTH,
      lazyMessage('validation.description.max', { max: PRODUCT_DESCRIPTION_MAX_LENGTH }),
    ),
  price: z
    .string()
    .min(1, lazyMessage('validation.price.required'))
    .transform((raw, ctx) => {
      const value = parsePrice(raw);
      if (value === undefined) {
        ctx.addIssue({
          code: 'custom',
          message: translate('validation.price.invalid'),
        });
        return z.NEVER;
      }
      if (value <= 0) {
        ctx.addIssue({ code: 'custom', message: translate('validation.price.positive') });
        return z.NEVER;
      }
      if (value > PRODUCT_MAX_PRICE) {
        ctx.addIssue({ code: 'custom', message: translate('validation.price.max') });
        return z.NEVER;
      }
      return value;
    }),
  categoryId: z.string().min(1, lazyMessage('validation.category.required')),
  isVisible: z.boolean(),
});

/** Giá trị trong form (giá là chuỗi người dùng gõ). */
export type ProductFormInput = z.input<typeof productSchema>;
/** Giá trị sau khi Zod kiểm + đổi kiểu (giá là số đồng) — gửi lên API. */
export type ProductFormOutput = z.output<typeof productSchema>;
