import type {
  GetAdminDailyOrderStatsParams,
  ListAdminCategoriesParams,
  ListAdminOrdersParams,
  ListAdminProductsParams,
  ListProductsParams,
} from '@/shared/api/generated/model';

/**
 * Query key dùng chung cho TanStack Query (bảng query key trong skill FE §7).
 * Mutation invalidate theo tiền tố: vd. admin sửa sản phẩm → `qk.products.all` làm mới cả list lẫn detail.
 */
export const qk = {
  products: {
    all: ['products'] as const,
    lists: ['products', 'list'] as const,
    list: (params: ListProductsParams) => ['products', 'list', params] as const,
    detail: (id: string) => ['products', 'detail', id] as const,
  },
  categories: ['categories'] as const,
  /** Giỏ của khách đang đăng nhập (một giỏ/phiên). Đăng xuất → `queryClient.clear()` xoá luôn. */
  cart: ['cart'] as const,
  /** Đơn của khách đang đăng nhập (list + detail). Đặt/huỷ đơn → invalidate `qk.myOrders.all`. */
  myOrders: {
    all: ['my-orders'] as const,
    detail: (id: string) => ['my-orders', id] as const,
  },
  /** Dữ liệu trang quản trị (không cache phía server, gồm cả sản phẩm ẩn) — tách khỏi key public. */
  admin: {
    categories: {
      all: ['admin', 'categories'] as const,
      list: (params: ListAdminCategoriesParams) => ['admin', 'categories', 'list', params] as const,
    },
    products: {
      all: ['admin', 'products'] as const,
      lists: ['admin', 'products', 'list'] as const,
      list: (params: ListAdminProductsParams) => ['admin', 'products', 'list', params] as const,
      detail: (id: string) => ['admin', 'products', 'detail', id] as const,
    },
    /** Đơn của mọi khách (màn 11). Chuyển trạng thái → ghi `detail` + invalidate `lists`. */
    orders: {
      all: ['admin', 'orders'] as const,
      lists: ['admin', 'orders', 'list'] as const,
      list: (params: ListAdminOrdersParams) => ['admin', 'orders', 'list', params] as const,
      detail: (id: string) => ['admin', 'orders', 'detail', id] as const,
      /** Thống kê theo ngày (N10). Chuyển trạng thái đơn đổi số theo trạng thái/doanh thu → invalidate `stats.all`. */
      stats: {
        all: ['admin', 'orders', 'stats'] as const,
        daily: (params: GetAdminDailyOrderStatsParams) =>
          ['admin', 'orders', 'stats', 'daily', params] as const,
      },
    },
  },
};
