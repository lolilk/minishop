import type { ReactNode } from 'react';
import { Button } from '@/shared/components/ui/button';
import { useT } from '@/shared/i18n';

interface ErrorPanelProps {
  title: string;
  onRetry: () => void;
  retrying?: boolean;
}

/** Trạng thái lỗi: thông điệp thân thiện (không hiện `error.message` thô) + nút "Thử lại" (refetch). */
export function ErrorPanel({ title, onRetry, retrying = false }: ErrorPanelProps) {
  const { t } = useT();
  return (
    <div
      role="alert"
      className="flex flex-col items-center gap-3 rounded-xl border border-dashed px-4 py-12 text-center"
    >
      <p className="font-medium">{title}</p>
      <p className="text-sm text-muted-foreground">{t('error.networkHint')}</p>
      <Button onClick={onRetry} disabled={retrying}>
        {retrying ? t('common.retrying') : t('common.retry')}
      </Button>
    </div>
  );
}

interface EmptyPanelProps {
  title: string;
  description?: string;
  action?: ReactNode;
}

/** Trạng thái rỗng: thông điệp + hành động tiếp theo. */
export function EmptyPanel({ title, description, action }: EmptyPanelProps) {
  return (
    <div className="flex flex-col items-center gap-3 rounded-xl border border-dashed px-4 py-12 text-center">
      <p className="font-medium">{title}</p>
      {description !== undefined && <p className="text-sm text-muted-foreground">{description}</p>}
      {action}
    </div>
  );
}
