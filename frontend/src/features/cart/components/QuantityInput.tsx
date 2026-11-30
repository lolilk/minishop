import { Minus, Plus } from 'lucide-react';
import { useState } from 'react';
import { Button } from '@/shared/components/ui/button';
import { Input } from '@/shared/components/ui/input';
import { useT } from '@/shared/i18n';
import {
  clampQuantity,
  MAX_QUANTITY,
  MIN_QUANTITY,
  parseQuantity,
} from '@/features/cart/cart-model';

interface QuantityInputProps {
  /** Id duy nhất của ô nhập (để gắn `<label>`). */
  id: string;
  /** Tên sản phẩm — đưa vào nhãn nút "−"/"+" và ô nhập cho trình đọc màn hình. */
  productName: string;
  value: number;
  disabled?: boolean;
  onChange: (quantity: number) => void;
}

/**
 * Bộ chỉnh số lượng 1–99: nút "−", ô nhập số, nút "+".
 * - Ô nhập: gõ tự do (bản nháp cục bộ), chỉ gửi khi Enter hoặc rời ô; số ngoài 1–99 được ép về biên,
 *   chữ / rỗng thì trả về số cũ. Esc huỷ bản nháp.
 * - Không đổi gì (cùng số) thì không gọi `onChange` → không gửi request thừa.
 */
export function QuantityInput({
  id,
  productName,
  value,
  disabled = false,
  onChange,
}: QuantityInputProps) {
  /** `null` = không đang gõ → hiện đúng số trong giỏ (kể cả khi giỏ đổi do optimistic/refetch). */
  const [draft, setDraft] = useState<string | null>(null);
  const { t } = useT();

  const commit = (next: number) => {
    const quantity = clampQuantity(next);
    if (quantity !== value) onChange(quantity);
  };

  const commitDraft = () => {
    if (draft === null) return;
    const parsed = parseQuantity(draft);
    setDraft(null);
    if (parsed !== undefined) commit(parsed);
  };

  return (
    <div className="flex items-center gap-1">
      <Button
        type="button"
        variant="outline"
        size="icon-lg"
        aria-label={t('cart.decrease', { name: productName })}
        disabled={disabled || value <= MIN_QUANTITY}
        onClick={() => {
          commit(value - 1);
        }}
      >
        <Minus aria-hidden="true" />
      </Button>
      <label htmlFor={id} className="sr-only">
        {t('cart.quantityOf', { name: productName })}
      </label>
      <Input
        id={id}
        type="text"
        inputMode="numeric"
        pattern="[0-9]*"
        autoComplete="off"
        maxLength={3}
        aria-describedby={`${id}-hint`}
        disabled={disabled}
        value={draft ?? String(value)}
        onChange={(e) => {
          setDraft(e.target.value);
        }}
        onBlur={commitDraft}
        onKeyDown={(e) => {
          if (e.key === 'Enter') {
            e.preventDefault();
            commitDraft();
          } else if (e.key === 'Escape') {
            setDraft(null);
          }
        }}
        className="h-9 w-14 text-center tabular-nums"
      />
      <span id={`${id}-hint`} className="sr-only">
        {t('cart.quantityHint', { min: MIN_QUANTITY, max: MAX_QUANTITY })}
      </span>
      <Button
        type="button"
        variant="outline"
        size="icon-lg"
        aria-label={t('cart.increase', { name: productName })}
        disabled={disabled || value >= MAX_QUANTITY}
        onClick={() => {
          commit(value + 1);
        }}
      >
        <Plus aria-hidden="true" />
      </Button>
    </div>
  );
}
