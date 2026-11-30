import { QueryClient } from '@tanstack/react-query';
import { problemStatus } from '@/shared/api/problem';

/**
 * Thử lại 1 lần cho lỗi mạng/5xx; KHÔNG thử lại lỗi 4xx (404 sản phẩm không có, 400, 401/403…):
 * gọi lại cũng cho cùng kết quả, chỉ làm người dùng chờ lâu hơn.
 */
export function retryTransientErrors(failureCount: number, error: unknown): boolean {
  const status = problemStatus(error);
  if (status !== undefined && status >= 400 && status < 500) return false;
  return failureCount < 1;
}

export function createQueryClient(): QueryClient {
  return new QueryClient({
    defaultOptions: {
      queries: {
        staleTime: 30_000,
        retry: retryTransientErrors,
        refetchOnWindowFocus: false,
      },
    },
  });
}
