import type { ComponentProps } from 'react';
import { Input } from '@/shared/components/ui/input';
import { Label } from '@/shared/components/ui/label';

interface TextFieldProps extends Omit<ComponentProps<'input'>, 'id'> {
  /** id của input; id của gợi ý/lỗi sinh từ đây. */
  id: string;
  label: string;
  /** Gợi ý luôn hiển thị dưới ô (vd. quy tắc mật khẩu). */
  hint?: string;
  /** Thông báo lỗi (từ Zod hoặc server). */
  error?: string | undefined;
}

/**
 * Ô nhập có `<label for>`, gợi ý và lỗi gắn với input qua `aria-describedby`, `aria-invalid` khi có lỗi.
 * Dùng với `{...register('field')}` của React Hook Form (React 19: `ref` là prop thường).
 */
export function TextField({ id, label, hint, error, ...inputProps }: TextFieldProps) {
  const hintId = hint ? `${id}-hint` : undefined;
  const errorId = error ? `${id}-error` : undefined;
  const describedBy = [hintId, errorId].filter(Boolean).join(' ') || undefined;

  return (
    <div className="flex flex-col gap-1.5">
      <Label htmlFor={id}>{label}</Label>
      <Input
        id={id}
        aria-invalid={error ? true : undefined}
        aria-describedby={describedBy}
        className="h-10"
        {...inputProps}
      />
      {hint && (
        <p id={hintId} className="text-xs text-muted-foreground">
          {hint}
        </p>
      )}
      {error && (
        <p id={errorId} className="text-sm text-destructive">
          {error}
        </p>
      )}
    </div>
  );
}
