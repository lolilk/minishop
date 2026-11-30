import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render } from '@testing-library/react';
import { createMemoryRouter, type InitialEntry, type RouteObject } from 'react-router';
import { RouterProvider } from 'react-router/dom';
import { Toaster } from 'sonner';
import { AppProviders } from '@/app/providers';

interface RenderRoutesOptions {
  /** Gắn `<Toaster />` của sonner để test đọc được toast (mặc định không). */
  toaster?: boolean;
}

/** Render cây route với router trong bộ nhớ và QueryClient riêng cho mỗi test. */
export function renderRoutes(
  routes: RouteObject[],
  initialEntry: InitialEntry = '/',
  { toaster = false }: RenderRoutesOptions = {},
) {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const router = createMemoryRouter(routes, { initialEntries: [initialEntry] });
  return {
    router,
    queryClient,
    ...render(
      <QueryClientProvider client={queryClient}>
        <RouterProvider router={router} />
        {toaster && <Toaster />}
      </QueryClientProvider>,
    ),
  };
}

/**
 * Render cây route bên trong `AppProviders` thật (QueryClient của app, vòng đời phiên `useAuthSession`,
 * Toaster). Dùng khi test cần hành vi toàn app như xoá cache khi đăng xuất.
 * Lưu ý: store đang `unknown` thì app sẽ gọi /auth/refresh — test phải khai báo handler.
 */
export function renderApp(routes: RouteObject[], initialEntry: InitialEntry = '/') {
  const router = createMemoryRouter(routes, { initialEntries: [initialEntry] });
  return {
    router,
    ...render(
      <AppProviders>
        <RouterProvider router={router} />
      </AppProviders>,
    ),
  };
}
