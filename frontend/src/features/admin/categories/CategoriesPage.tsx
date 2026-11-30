import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Pencil, Plus, Trash2 } from 'lucide-react';
import { useState, type ReactNode } from 'react';
import { Link, useSearchParams } from 'react-router';
import { toast } from 'sonner';
import {
  ADMIN_PAGE_SIZE,
  adminPageSearch,
  parseAdminPage,
  totalPagesOf,
} from '@/features/admin/admin-paging';
import { CategoryFormDialog } from '@/features/admin/categories/CategoryFormDialog';
import { adminCategoryListQueryOptions } from '@/features/admin/categories/queries';
import { ConfirmDialog } from '@/features/admin/components/ConfirmDialog';
import { TableSkeleton } from '@/features/admin/components/TableSkeleton';
import { invalidateAfterCategoryChange } from '@/features/admin/invalidate';
import { deleteCategory } from '@/shared/api/generated';
import type { AdminCategoryDto } from '@/shared/api/generated/model';
import { problemMessage, problemStatus } from '@/shared/api/problem';
import { Pagination } from '@/shared/components/pagination';
import { EmptyPanel, ErrorPanel } from '@/shared/components/status-panels';
import { Button } from '@/shared/components/ui/button';
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '@/shared/components/ui/table';
import { translate, useT, type Translate } from '@/shared/i18n';
import { cn } from '@/shared/lib/utils';
import { useDocumentTitle } from '@/shared/lib/use-document-title';

type FormState = { open: false } | { open: true; category: AdminCategoryDto | null };

function productUsage(category: AdminCategoryDto, t: Translate): string {
  return category.deletedProductCount > 0
    ? t('admin.categories.usageWithDeleted', {
        active: category.productCount,
        deleted: category.deletedProductCount,
      })
    : String(category.productCount);
}

/** Màn 9 — Admin danh mục (F15): bảng phân trang, tạo/đổi tên bằng dialog, xoá có xác nhận. */
export function Component() {
  const { t } = useT();
  useDocumentTitle(t('admin.categories.pageTitle'));
  const [searchParams] = useSearchParams();
  const page = parseAdminPage(searchParams);
  const queryClient = useQueryClient();
  const categories = useQuery(adminCategoryListQueryOptions({ page, pageSize: ADMIN_PAGE_SIZE }));

  const [form, setForm] = useState<FormState>({ open: false });
  const [toDelete, setToDelete] = useState<AdminCategoryDto | null>(null);

  const remove = useMutation({
    mutationFn: (category: AdminCategoryDto) => deleteCategory(category.id),
    onSuccess: (_data, category) => {
      toast.success(translate('admin.categories.deleted', { name: category.name }));
    },
    onError: (error) => {
      const status = problemStatus(error);
      if (status === 409) {
        // `category.has_products`: server nêu số sản phẩm còn gắn → hiện nguyên văn.
        toast.error(problemMessage(error) ?? translate('admin.categories.cannotDelete'));
      } else if (status === 404) {
        toast.error(translate('admin.categories.gone'));
      } else {
        toast.error(translate('admin.categories.deleteFailed'));
      }
    },
    onSettled: async () => {
      setToDelete(null);
      await invalidateAfterCategoryChange(queryClient);
    },
  });

  const openCreate = () => {
    setForm({ open: true, category: null });
  };
  const hrefFor = (p: number) => ({ search: adminPageSearch(p) });

  const data = categories.data;
  const totalPages = data ? totalPagesOf(data) : 0;

  let statusText = '';
  if (categories.isPending) statusText = t('admin.categories.loading');
  else if (data) statusText = t('admin.categories.count', { count: data.totalCount });

  let content: ReactNode;
  if (categories.isPending) {
    content = <TableSkeleton columns={3} />;
  } else if (categories.isError) {
    content = (
      <ErrorPanel
        title={t('admin.categories.listError')}
        retrying={categories.isFetching}
        onRetry={() => {
          void categories.refetch();
        }}
      />
    );
  } else if (categories.data.totalCount === 0) {
    content = (
      <EmptyPanel
        title={t('admin.categories.empty')}
        description={t('admin.categories.emptyHint')}
        action={<Button onClick={openCreate}>{t('admin.categories.add')}</Button>}
      />
    );
  } else if (categories.data.items.length === 0) {
    content = (
      <EmptyPanel
        title={t('admin.categories.pageEmpty')}
        action={
          <Button asChild>
            <Link to={hrefFor(Math.max(totalPages, 1))}>{t('catalog.lastPage')}</Link>
          </Button>
        }
      />
    );
  } else {
    content = (
      <>
        <Table
          aria-label={t('admin.categories.listLabel')}
          aria-busy={categories.isPlaceholderData}
          className={cn(categories.isPlaceholderData && 'opacity-60')}
        >
          <TableHeader>
            <TableRow>
              <TableHead scope="col">{t('admin.categories.name')}</TableHead>
              <TableHead scope="col" className="text-right">
                {t('admin.categories.productCount')}
              </TableHead>
              <TableHead scope="col" className="text-right">
                {t('admin.col.actions')}
              </TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {categories.data.items.map((category) => (
              <TableRow key={category.id}>
                <TableCell className="font-medium whitespace-normal">{category.name}</TableCell>
                <TableCell className="text-right tabular-nums">
                  {productUsage(category, t)}
                </TableCell>
                <TableCell className="text-right">
                  <div className="flex justify-end gap-1">
                    <Button
                      variant="outline"
                      size="sm"
                      aria-label={t('admin.categories.renameNamed', { name: category.name })}
                      onClick={() => {
                        setForm({ open: true, category });
                      }}
                    >
                      <Pencil aria-hidden="true" />
                      <span className="hidden sm:inline">{t('common.edit')}</span>
                    </Button>
                    <Button
                      variant="destructive"
                      size="sm"
                      aria-label={t('admin.categories.deleteNamed', { name: category.name })}
                      onClick={() => {
                        setToDelete(category);
                      }}
                    >
                      <Trash2 aria-hidden="true" />
                      <span className="hidden sm:inline">{t('common.delete')}</span>
                    </Button>
                  </div>
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
        <Pagination
          page={page}
          totalPages={totalPages}
          hrefFor={hrefFor}
          label={t('pagination.categories')}
        />
      </>
    );
  }

  return (
    <section className="flex flex-col gap-4" aria-labelledby="admin-categories-heading">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h1 id="admin-categories-heading" className="text-2xl font-semibold">
          {t('admin.nav.categories')}
        </h1>
        <Button onClick={openCreate}>
          <Plus aria-hidden="true" />
          {t('admin.categories.add')}
        </Button>
      </div>
      <p role="status" className="text-sm text-muted-foreground">
        {statusText}
      </p>
      {content}

      <CategoryFormDialog
        open={form.open}
        category={form.open ? form.category : null}
        onOpenChange={(open) => {
          if (!open) setForm({ open: false });
        }}
      />
      <ConfirmDialog
        open={toDelete !== null}
        onOpenChange={(open) => {
          if (!open) setToDelete(null);
        }}
        title={t('admin.categories.deleteConfirmTitle')}
        description={
          toDelete ? t('admin.categories.deleteConfirmDescription', { name: toDelete.name }) : ''
        }
        confirmLabel={t('admin.categories.deleteConfirm')}
        pendingLabel={t('common.deleting')}
        pending={remove.isPending}
        onConfirm={() => {
          if (toDelete) remove.mutate(toDelete);
        }}
      />
    </section>
  );
}
