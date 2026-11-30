// Public API của feature `catalog`. Chỉ export ra ngoài qua file này.
// Trang danh sách / chi tiết được nạp lazy theo đường dẫn module (`@/features/catalog/ProductListPage`…).
export {
  categoriesQueryOptions,
  productDetailQueryOptions,
  productListQueryOptions,
} from '@/features/catalog/queries';
