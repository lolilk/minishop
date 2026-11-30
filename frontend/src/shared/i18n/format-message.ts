import { INTL_LOCALE, type Locale } from './locale';
import type { ParamValue } from './types';

const pluralRules = new Map<Locale, Intl.PluralRules>();

function pluralCategory(locale: Locale, count: number): Intl.LDMLPluralRule {
  let rules = pluralRules.get(locale);
  if (!rules) {
    rules = new Intl.PluralRules(INTL_LOCALE[locale]);
    pluralRules.set(locale, rules);
  }
  return rules.select(count);
}

/**
 * Dựng chuỗi hiển thị từ mẫu trong từ điển.
 *
 * - Nội suy: `{name}` → `params.name`. Tham số không truyền thì giữ nguyên `{name}` (dễ thấy khi thiếu).
 * - Số nhiều kiểu Laravel `trans_choice`: mẫu `'{count} item|{count} items'` chọn vế theo `Intl.PluralRules`
 *   của locale với `params.count` (`one` → vế đầu, còn lại → vế sau). Tiếng Việt không chia số nhiều nên
 *   từ điển `vi` không dùng `|`. Mẫu có `|` mà không có `count` → vế sau.
 */
export function formatMessage(
  template: string,
  params: Readonly<Record<string, ParamValue>> | undefined,
  locale: Locale,
): string {
  let message = template;
  const bar = template.indexOf('|');
  if (bar !== -1) {
    const count = params?.count;
    const one = typeof count === 'number' && pluralCategory(locale, count) === 'one';
    message = one ? template.slice(0, bar) : template.slice(bar + 1);
  }
  if (!params) return message;
  return message.replace(/\{(\w+)\}/g, (match, name: string) => {
    const value = params[name];
    return value === undefined ? match : String(value);
  });
}
