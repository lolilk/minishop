import { keepPreviousData, queryOptions } from '@tanstack/react-query';
import { listAdminCategories } from '@/shared/api/generated';
import type { ListAdminCategoriesParams } from '@/shared/api/generated/model';
import { qk } from '@/shared/lib/query-keys';

export function adminCategoryListQueryOptions(params: ListAdminCategoriesParams) {
  return queryOptions({
    queryKey: qk.admin.categories.list(params),
    queryFn: ({ signal }) => listAdminCategories(params, undefined, signal),
    placeholderData: keepPreviousData,
  });
}
