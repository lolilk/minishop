import { z } from 'zod';
import { lazyMessage } from '@/shared/i18n';

/** Khớp `CategoryNameRules` (backend): bắt buộc, trim, ≤ 100 ký tự. Trùng tên do server kiểm (409). */
export const CATEGORY_NAME_MAX_LENGTH = 100;

export const categorySchema = z.object({
  name: z
    .string()
    .trim()
    .min(1, lazyMessage('validation.categoryName.required'))
    .max(
      CATEGORY_NAME_MAX_LENGTH,
      lazyMessage('validation.categoryName.max', { max: CATEGORY_NAME_MAX_LENGTH }),
    ),
});

export type CategoryFormValues = z.infer<typeof categorySchema>;
