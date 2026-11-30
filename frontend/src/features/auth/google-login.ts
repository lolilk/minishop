import { isSafeInternalPath } from '@/features/auth/return-to';
import { translate } from '@/shared/i18n';

/** Endpoint bắt đầu luồng OAuth2 (API `Challenge` sang Google, xong thì 302 về `returnUrl` kèm refresh cookie). */
export const GOOGLE_LOGIN_PATH = '/api/v1/auth/google';

/**
 * Link điều hướng TOÀN TRANG tới API (không fetch, không form POST vì CSP `form-action 'self'`).
 * `returnUrl` chỉ là đường dẫn nội bộ (server cũng kiểm lại); không hợp lệ → `/`.
 */
export function googleLoginHref(returnTo: string): string {
  const safe = isSafeInternalPath(returnTo) ? returnTo : '/';
  return `${GOOGLE_LOGIN_PATH}?returnUrl=${encodeURIComponent(safe)}`;
}

/** Tham số `?error=` mà API gắn khi chuyển về `/login` sau khi đăng nhập Google thất bại. */
export const GOOGLE_ERROR_PARAM = 'error';

type GoogleErrorKey = 'auth.google.notAllowed' | 'auth.google.lockedOut' | 'auth.google.failed';

const GOOGLE_ERROR_MESSAGES: ReadonlyMap<string, GoogleErrorKey> = new Map([
  ['google_not_allowed', 'auth.google.notAllowed'],
  ['google_locked_out', 'auth.google.lockedOut'],
  ['google_failed', 'auth.google.failed'],
]);

/**
 * Mã lỗi từ URL là dữ liệu chưa tin cậy: chỉ tra bảng cố định, mã lạ → thông điệp chung (không in mã ra màn).
 * Dịch theo ngôn ngữ hiện tại lúc gọi.
 */
export function googleErrorMessage(code: string): string {
  return translate(GOOGLE_ERROR_MESSAGES.get(code) ?? 'auth.google.failed');
}
