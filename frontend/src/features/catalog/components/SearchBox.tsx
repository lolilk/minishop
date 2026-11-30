import { Search } from 'lucide-react';
import { useEffect, useEffectEvent, useId, useState } from 'react';
import { Input } from '@/shared/components/ui/input';
import { Label } from '@/shared/components/ui/label';
import { normalizeSearch, SEARCH_MAX_LENGTH } from '@/features/catalog/product-filter';
import { useT } from '@/shared/i18n';

/** Thời gian chờ sau lần gõ cuối trước khi ghi từ khoá lên URL (và gọi API). */
export const SEARCH_DEBOUNCE_MS = 300;

interface SearchBoxProps {
  /** Từ khoá hiện tại trên URL (đã chuẩn hoá). */
  value: string | undefined;
  onCommit: (search: string | undefined) => void;
}

/**
 * Ô tìm kiếm có debounce. Chữ đang gõ là state cục bộ; chỉ ghi lên URL khi ngừng gõ 300ms hoặc
 * nhấn Enter. URL đổi từ bên ngoài (back/forward, "Xoá bộ lọc") → ô nhập cập nhật theo.
 */
export function SearchBox({ value, onCommit }: SearchBoxProps) {
  const id = useId();
  const { t } = useT();
  const [text, setText] = useState(value ?? '');
  const [syncedValue, setSyncedValue] = useState(value);

  // URL đổi từ bên ngoài → đồng bộ ô nhập (điều chỉnh state trong lúc render, không cần effect).
  // Không ghi đè khi chữ đang gõ đã tương đương URL (vd. "áo " vs "áo"), để không nuốt dấu cách.
  if (value !== syncedValue) {
    setSyncedValue(value);
    if (normalizeSearch(text) !== value) setText(value ?? '');
  }

  const commit = useEffectEvent((next: string | undefined) => {
    onCommit(next);
  });

  useEffect(() => {
    const next = normalizeSearch(text);
    if (next === value) return;
    const timer = setTimeout(() => {
      commit(next);
    }, SEARCH_DEBOUNCE_MS);
    return () => {
      clearTimeout(timer);
    };
  }, [text, value]);

  return (
    <form
      role="search"
      className="flex flex-col gap-1.5"
      onSubmit={(event) => {
        event.preventDefault();
        const next = normalizeSearch(text);
        if (next !== value) onCommit(next);
      }}
    >
      <Label htmlFor={id}>{t('catalog.search')}</Label>
      <div className="relative">
        <Search
          aria-hidden="true"
          className="pointer-events-none absolute top-1/2 left-2.5 size-4 -translate-y-1/2 text-muted-foreground"
        />
        <Input
          id={id}
          type="search"
          value={text}
          maxLength={SEARCH_MAX_LENGTH}
          placeholder={t('catalog.searchPlaceholder')}
          autoComplete="off"
          enterKeyHint="search"
          className="h-9 pl-8"
          onChange={(event) => {
            setText(event.target.value);
          }}
        />
      </div>
    </form>
  );
}
