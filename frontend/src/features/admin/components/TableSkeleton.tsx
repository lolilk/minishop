import { Skeleton } from '@/shared/components/ui/skeleton';

interface TableSkeletonProps {
  rows?: number;
  columns: number;
}

/** Khung giữ chỗ cùng bố cục bảng thật (chống nhảy layout); trình đọc màn hình chỉ nghe dòng trạng thái. */
export function TableSkeleton({ rows = 5, columns }: TableSkeletonProps) {
  return (
    <div
      aria-hidden="true"
      data-testid="table-skeleton"
      className="flex flex-col gap-3 rounded-xl border p-4"
    >
      {Array.from({ length: rows }, (_, row) => (
        <div key={row} className="flex items-center gap-4">
          {Array.from({ length: columns }, (_, col) => (
            <Skeleton key={col} className={col === 0 ? 'h-9 flex-[2]' : 'h-9 flex-1'} />
          ))}
        </div>
      ))}
    </div>
  );
}
