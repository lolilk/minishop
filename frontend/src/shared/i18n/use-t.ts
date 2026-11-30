import { useMemo } from 'react';
import { translateWith, useI18nStore } from './i18n-store';
import type { Locale } from './locale';
import type { Translate } from './types';

/**
 * Hàm dịch cho component: `const { t } = useT(); t('cart.title')`.
 * Đăng ký vào store nên component tự render lại khi đổi ngôn ngữ (kể cả giá/ngày định dạng theo locale).
 */
export function useT(): { t: Translate; locale: Locale } {
  const messages = useI18nStore((s) => s.messages);
  const locale = useI18nStore((s) => s.locale);
  const t = useMemo(() => translateWith(messages, locale), [messages, locale]);
  return { t, locale };
}
