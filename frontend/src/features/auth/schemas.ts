import { z } from 'zod';
import { lazyMessage, translate } from '@/shared/i18n';

/**
 * Rule khớp validator backend:
 * - Đăng ký: `RegisterCommandValidator` (họ tên ≤ 100, email ≤ 254 đúng định dạng) + policy mật khẩu Identity
 *   (≥ 8 ký tự, có chữ hoa, chữ thường, chữ số, ký tự không phải chữ/số). Thông báo trùng văn bản của server.
 * - Đăng nhập: `LoginCommandValidator` chỉ yêu cầu có nhập (không áp policy mật khẩu).
 * Thông báo dùng `lazyMessage` → dịch LÚC VALIDATE theo ngôn ngữ đang chọn (schema vẫn là hằng module).
 * Server vẫn kiểm tra lại; lỗi server (vd. email trùng) đổ vào đúng ô bằng `applyProblemToForm`.
 */
export const FULL_NAME_MAX_LENGTH = 100;
export const EMAIL_MAX_LENGTH = 254;
export const PASSWORD_MIN_LENGTH = 8;

const email = z
  .string()
  .trim()
  .min(1, lazyMessage('validation.email.required'))
  .max(EMAIL_MAX_LENGTH, lazyMessage('validation.email.tooLong'))
  .regex(z.regexes.email, lazyMessage('validation.email.invalid'));

export const loginSchema = z.object({
  email: z.string().trim().min(1, lazyMessage('validation.email.required')),
  password: z.string().min(1, lazyMessage('validation.password.required')),
});

export const registerSchema = z
  .object({
    fullName: z
      .string()
      .trim()
      .min(1, lazyMessage('validation.fullName.required'))
      .max(
        FULL_NAME_MAX_LENGTH,
        lazyMessage('validation.fullName.max', { max: FULL_NAME_MAX_LENGTH }),
      ),
    email,
    password: z
      .string()
      .min(1, lazyMessage('validation.password.required'))
      .min(
        PASSWORD_MIN_LENGTH,
        lazyMessage('validation.password.min', { min: PASSWORD_MIN_LENGTH }),
      )
      .regex(/\p{Lu}/u, lazyMessage('validation.password.upper'))
      .regex(/\p{Ll}/u, lazyMessage('validation.password.lower'))
      .regex(/[0-9]/, lazyMessage('validation.password.digit'))
      .regex(/[^\p{L}\p{N}]/u, lazyMessage('validation.password.special')),
    confirmPassword: z.string().min(1, lazyMessage('validation.confirmPassword.required')),
  })
  .refine((data) => data.password === data.confirmPassword, {
    path: ['confirmPassword'],
    error: () => translate('validation.confirmPassword.mismatch'),
  });

/** Mã OTP xác thực email khi đăng ký: đúng 6 chữ số (khớp `VerifyRegistrationCommandValidator`). */
export const OTP_LENGTH = 6;

export const verifyRegistrationSchema = z.object({
  otp: z
    .string()
    .trim()
    .regex(new RegExp(`^[0-9]{${String(OTP_LENGTH)}}$`), lazyMessage('validation.otp.format')),
});

export type LoginFormValues = z.infer<typeof loginSchema>;
export type RegisterFormValues = z.infer<typeof registerSchema>;
export type VerifyRegistrationFormValues = z.infer<typeof verifyRegistrationSchema>;
