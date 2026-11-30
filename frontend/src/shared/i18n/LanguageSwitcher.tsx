import { useI18nStore } from './i18n-store';
import { isLocale, LOCALE_NAME, LOCALES } from './locale';
import { useT } from './use-t';

/**
 * Chọn ngôn ngữ trên header. `<select>` gốc: bàn phím, trình đọc màn hình và bàn phím ảo
 * trên mobile đều sẵn có. Nhãn ẩn ("Ngôn ngữ"/"Language") gắn bằng `<label for>`; mỗi lựa chọn mang `lang`
 * riêng để trình đọc màn hình đọc "English" bằng giọng tiếng Anh. Rộng ≈ 120px — vừa header 375px (flex-wrap).
 */
export function LanguageSwitcher() {
  const { t, locale } = useT();
  const setLocale = useI18nStore((s) => s.setLocale);

  return (
    <div className="relative inline-flex items-center">
      <label htmlFor="language-switcher" className="sr-only">
        {t('language.label')}
      </label>
      <select
        id="language-switcher"
        value={locale}
        onChange={(event) => {
          const next = event.target.value;
          if (isLocale(next)) void setLocale(next);
        }}
        className="h-9 rounded-lg border bg-background py-1 px-2 text-sm outline-none focus-visible:border-ring focus-visible:ring-3 focus-visible:ring-ring/50"
      >
        {LOCALES.map((value) => (
          <option key={value} value={value} lang={value}>
            {LOCALE_NAME[value]}
          </option>
        ))}
      </select>
    </div>
  );
}
