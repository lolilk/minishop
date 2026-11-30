import { create } from 'zustand';
import { formatMessage } from './format-message';
import { DEFAULT_LOCALE, readLocale, saveLocale, type Locale } from './locale';
import { vi } from './messages/vi';
import type { MessageKey, Messages, Translate, TranslateArgs } from './types';

/**
 * Nạp từ điển theo ngôn ngữ. `vi` (mặc định, nguồn) nằm sẵn trong bundle đầu; `en` tách chunk riêng bằng
 * `import()` — người dùng tiếng Việt không phải tải bản dịch (giữ ngân sách tải đầu ≤ 200 KB gzip).
 */
const loaders: Readonly<Record<Locale, () => Promise<Messages>>> = {
  vi: () => Promise.resolve(vi),
  en: () => import('./messages/en').then((m) => m.en),
};

interface I18nState {
  locale: Locale;
  messages: Messages;
  /** Đổi ngôn ngữ: nạp từ điển (lazy) rồi mới chuyển — UI không bao giờ hiện khoá trần. */
  setLocale: (locale: Locale) => Promise<void>;
}

/** Áp lên `<html lang>`: trình đọc màn hình đọc đúng giọng, trình duyệt gạch chính tả/dịch trang đúng ngôn ngữ. */
function applyHtmlLang(locale: Locale): void {
  document.documentElement.lang = locale;
}

/** Lần gọi `setLocale` mới nhất — bấm vi → en → vi nhanh thì kết quả nạp cũ không được ghi đè lựa chọn sau. */
let latestRequest = 0;

/** Trạng thái UI toàn cục (skill §7: ngôn ngữ là UI state → Zustand, như theme). */
export const useI18nStore = create<I18nState>()((set) => ({
  locale: DEFAULT_LOCALE,
  messages: vi,
  setLocale: async (locale) => {
    const request = ++latestRequest;
    saveLocale(locale);
    let messages: Messages;
    try {
      messages = await loaders[locale]();
    } catch {
      // Không tải được chunk bản dịch (mạng, bản deploy mới đổi tên file) → giữ ngôn ngữ đang dùng.
      return;
    }
    if (request !== latestRequest) return;
    applyHtmlLang(locale);
    set({ locale, messages });
  },
}));

/**
 * Gọi một lần trước khi render (main.tsx): khôi phục ngôn ngữ đã lưu. Với `en` phải chờ chunk bản dịch
 * để lần vẽ đầu đã đúng ngôn ngữ (không nháy tiếng Việt → tiếng Anh). Không bao giờ reject.
 */
export async function initI18n(): Promise<void> {
  const locale = readLocale();
  if (locale === DEFAULT_LOCALE) {
    applyHtmlLang(locale);
    return;
  }
  await useI18nStore.getState().setLocale(locale);
}

export function translateWith(messages: Messages, locale: Locale): Translate {
  return (key, ...args) => formatMessage(messages[key], args[0], locale);
}

/**
 * Dịch NGOÀI component (toast trong callback mutation, thông báo Zod lúc validate, sự kiện realtime):
 * đọc ngôn ngữ hiện tại tại thời điểm gọi. Trong component dùng `useT()` để tự render lại khi đổi ngôn ngữ.
 */
export const translate: Translate = (key, ...args) => {
  const { messages, locale } = useI18nStore.getState();
  return formatMessage(messages[key], args[0], locale);
};

/** Thông báo lỗi Zod dịch LÚC VALIDATE (không phải lúc nạp module): `z.string().min(1, lazyMessage('…'))`. */
export function lazyMessage<K extends MessageKey>(
  key: K,
  ...args: TranslateArgs<K>
): { error: () => string } {
  return { error: () => translate(key, ...args) };
}

export function getLocale(): Locale {
  return useI18nStore.getState().locale;
}
