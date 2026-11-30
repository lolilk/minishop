import { QueryClientProvider } from '@tanstack/react-query';
import { useState, type ReactNode } from 'react';
import { ErrorBoundary } from 'react-error-boundary';
import { Toaster } from 'sonner';
import { ErrorFallback } from '@/app/ErrorFallback';
import { useOrderStatusRealtime } from '@/features/orders';
import { useAuthSession } from '@/shared/auth';
import { createQueryClient } from '@/shared/lib/query-client';

interface AppProvidersProps {
  children: ReactNode;
}

export function AppProviders({ children }: AppProvidersProps) {
  const [queryClient] = useState(createQueryClient);
  useAuthSession(queryClient);
  // Sau useAuthSession: realtime chỉ chạy khi đã có phiên Customer (dừng khi đăng xuất).
  useOrderStatusRealtime(queryClient);

  return (
    <ErrorBoundary FallbackComponent={ErrorFallback}>
      <QueryClientProvider client={queryClient}>
        {children}
        <Toaster theme="light" richColors closeButton position="top-right" />
      </QueryClientProvider>
    </ErrorBoundary>
  );
}
