/**
 * Ngôn ngữ giao diện (N10 — i18n). Tiếng Việt là mặc định và là nguồn của từ điển; English là bản dịch.
 *
 * Mặc định LUÔN là `vi`, không đoán theo `navigator.language`: khách hàng mục tiêu là người Việt (giá VND),
 * và test/E2E (Playwright mặc định `en-US`) cần giao diện tất định — chọn tiếng Anh là thao tác chủ động,
 * được nhớ ở localStorage (tuỳ chọn hiển thị, không nhạy cảm).
 */
export const LOCALES = ['vi', 'en'] as const;
export type Locale = (typeof LOCALES)[number];

export const DEFAULT_LOCALE: Locale = 'vi';
export const LOCALE_STORAGE_KEY = 'minishop-locale';

/** BCP 47 cho `Intl` — `<html lang>` dùng mã ngắn (`vi`/`en`). */
export const INTL_LOCALE: Readonly<Record<Locale, string>> = { vi: 'vi-VN', en: 'en-US' };

/** Tên ngôn ngữ viết bằng chính ngôn ngữ đó (không dịch) — người không đọc được ngôn ngữ hiện tại vẫn nhận ra. */
export const LOCALE_NAME: Readonly<Record<Locale, string>> = { vi: 'Tiếng Việt', en: 'English' };

export function isLocale(value: unknown): value is Locale {
  return value === 'vi' || value === 'en';
}

/** Đọc lựa chọn đã lưu. Storage bị chặn hoặc giá trị lạ → mặc định `vi`. */
export function readLocale(): Locale {
  try {
    const stored = window.localStorage.getItem(LOCALE_STORAGE_KEY);
    return isLocale(stored) ? stored : DEFAULT_LOCALE;
  } catch {
    return DEFAULT_LOCALE;
  }
}

/** Lưu lựa chọn; mặc định thì xoá khoá. Storage lỗi → bỏ qua (chỉ mất ghi nhớ sau F5). */
export function saveLocale(locale: Locale): void {
  try {
    if (locale === DEFAULT_LOCALE) window.localStorage.removeItem(LOCALE_STORAGE_KEY);
    else window.localStorage.setItem(LOCALE_STORAGE_KEY, locale);
  } catch {
    // Bỏ qua: giao diện vẫn đổi ngay trong phiên này.
  }
}
