import type { RouteObject } from 'react-router';
import { RootLayout } from '@/app/layouts/RootLayout';
import { RouteError } from '@/app/RouteError';
import { AdminLayout } from '@/features/admin';
import { RequireAuth, RequireRole } from '@/features/auth';

/**
 * Mọi trang dùng `lazy` của React Router: module trang export `Component`.
 * Guard chỉ phục vụ UX — server vẫn kiểm tra quyền trên từng API.
 * - Trang cần đăng nhập (giỏ, đặt hàng, đơn của tôi — G4) đặt dưới `<RequireAuth />`.
 * - Khu quản trị đặt dưới `<RequireRole requiredRole="Admin" />`.
 */
export const routes: RouteObject[] = [
  {
    element: <RootLayout />,
    errorElement: <RouteError />,
    children: [
      { index: true, lazy: () => import('@/features/catalog/ProductListPage') },
      { path: 'products/:id', lazy: () => import('@/features/catalog/ProductDetailPage') },
      { path: 'login', lazy: () => import('@/features/auth/LoginPage') },
      { path: 'register', lazy: () => import('@/features/auth/RegisterPage') },
      {
        element: <RequireAuth />,
        children: [
          { path: 'cart', lazy: () => import('@/features/cart/CartPage') },
          { path: 'checkout', lazy: () => import('@/features/orders/CheckoutPage') },
          { path: 'orders', lazy: () => import('@/features/orders/MyOrdersPage') },
          { path: 'orders/:id', lazy: () => import('@/features/orders/OrderDetailPage') },
        ],
      },
      {
        path: 'admin',
        element: <RequireRole requiredRole="Admin" />,
        children: [
          {
            element: <AdminLayout />,
            children: [
              { index: true, lazy: () => import('@/features/admin/AdminHomePage') },
              {
                path: 'categories',
                lazy: () => import('@/features/admin/categories/CategoriesPage'),
              },
              { path: 'products', lazy: () => import('@/features/admin/products/ProductsPage') },
              { path: 'orders', lazy: () => import('@/features/admin/orders/OrdersPage') },
              {
                path: 'orders/:id',
                lazy: () => import('@/features/admin/orders/OrderDetailPage'),
              },
              { path: 'stats', lazy: () => import('@/features/admin/stats/OrderStatsPage') },
            ],
          },
        ],
      },
      { path: '*', lazy: () => import('@/app/NotFoundPage') },
    ],
  },
];
