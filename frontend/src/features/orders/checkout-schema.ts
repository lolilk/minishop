import { z } from 'zod';
import { lazyMessage } from '@/shared/i18n';

/**
 * Rule khớp validator backend của `PlaceOrderCommand`:
 * - Họ tên bắt buộc, ≤ 100 ký tự sau trim.
 * - SĐT Việt Nam: bỏ khoảng trắng/chấm/gạch rồi khớp đầu số di động hợp lệ.
 * - Địa chỉ 5–500 ký tự sau trim.
 * Server vẫn kiểm tra lại; lỗi 400 `errors.name|phone|address` đổ vào đúng ô.
 */
export const NAME_MAX_LENGTH = 100;
export const ADDRESS_MIN_LENGTH = 5;
export const ADDRESS_MAX_LENGTH = 500;

const PHONE_PATTERN = /^(?:\+?84|0)(3[2-9]|5[25689]|7[06-9]|8[1-9]|9\d)\d{7}$/;

/** Bỏ khoảng trắng, dấu chấm, dấu gạch như server làm trước khi so khớp. */
export function normalizePhone(value: string): string {
  return value.replace(/[\s.-]/g, '');
}

export const checkoutSchema = z.object({
  name: z
    .string()
    .trim()
    .min(1, lazyMessage('validation.recipientName.required'))
    .max(NAME_MAX_LENGTH, lazyMessage('validation.fullName.max', { max: NAME_MAX_LENGTH })),
  phone: z
    .string()
    .trim()
    .min(1, lazyMessage('validation.phone.required'))
    .refine((v) => PHONE_PATTERN.test(normalizePhone(v)), lazyMessage('validation.phone.invalid')),
  address: z
    .string()
    .trim()
    .min(1, lazyMessage('validation.address.required'))
    .min(ADDRESS_MIN_LENGTH, lazyMessage('validation.address.min', { min: ADDRESS_MIN_LENGTH }))
    .max(ADDRESS_MAX_LENGTH, lazyMessage('validation.address.max', { max: ADDRESS_MAX_LENGTH })),
});

export type CheckoutFormValues = z.infer<typeof checkoutSchema>;
