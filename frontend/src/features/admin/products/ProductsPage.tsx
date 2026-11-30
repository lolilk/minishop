import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ImageOff, Pencil, Plus, Trash2 } from 'lucide-react';
import { useState, type ReactNode } from 'react';
import { Link, useSearchParams } from 'react-router';
import { toast } from 'sonner';
import {
  ADMIN_PAGE_SIZE,
  adminPageSearch,
  parseAdminPage,
  totalPagesOf,
} from '@/features/admin/admin-paging';
import { ConfirmDialog } from '@/features/admin/components/ConfirmDialog';
import { TableSkeleton } from '@/features/admin/components/TableSkeleton';
import { invalidateAfterProductChange } from '@/features/admin/invalidate';
import { ProductFormDialog } from '@/features/admin/products/ProductFormDialog';
import { adminProductListQueryOptions } from '@/features/admin/products/queries';
import { deleteProduct, setProductVisibility } from '@/shared/api/generated';
import type { AdminProductDto } from '@/shared/api/generated/model';
import { problemMessage, problemStatus } from '@/shared/api/problem';
import { Pagination } from '@/shared/components/pagination';
import { EmptyPanel, ErrorPanel } from '@/shared/components/status-panels';
import { Button } from '@/shared/components/ui/button';
import { Switch } from '@/shared/components/ui/switch';
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from '@/shared/components/ui/table';
import { translate, useT } from '@/shared/i18n';
import { formatVnd } from '@/shared/lib/format';
import { cn } from '@/shared/lib/utils';
import { useDocumentTitle } from '@/shared/lib/use-document-title';

type FormState = { open: false } | { open: true; product: AdminProductDto | null };

/** Màn 10 — Admin sản phẩm (F16): bảng phân trang (gồm SP ẩn), thêm/sửa + ảnh, ẩn/hiện, xoá mềm. */
export function Component() {
  const { t, locale } = useT();
  useDocumentTitle(t('admin.products.pageTitle'));
  const [searchParams] = useSearchParams();
  const page = parseAdminPage(searchParams);
  const queryClient = useQueryClient();
  const products = useQuery(adminProductListQueryOptions({ page, pageSize: ADMIN_PAGE_SIZE }));

  const [form, setForm] = useState<FormState>({ open: false });
  const [toDelete, setToDelete] = useState<AdminProductDto | null>(null);

  const remove = useMutation({
    mutationFn: (product: AdminProductDto) => deleteProduct(product.id),
    onSuccess: (_data, product) => {
      toast.success(translate('admin.products.deleted', { name: product.name }));
    },
    onError: (error) => {
      toast.error(
        problemStatus(error) === 404
          ? translate('admin.products.gone')
          : translate('admin.products.deleteFailed'),
      );
    },
    onSettled: async () => {
      setToDelete(null);
      await invalidateAfterProductChange(queryClient);
    },
  });

  const openCreate = () => {
    setForm({ open: true, product: null });
  };
  const hrefFor = (p: number) => ({ search: adminPageSearch(p) });

  const data = products.data;
  const totalPages = data ? totalPagesOf(data) : 0;

  let statusText = '';
  if (products.isPending) statusText = t('catalog.loadingProducts');
  else if (data) statusText = t('admin.products.count', { count: data.totalCount });

  let content: ReactNode;
  if (products.isPending) {
    content = <TableSkeleton columns={5} />;
  } else if (products.isError) {
    content = (
      <ErrorPanel
        title={t('catalog.listError')}
        retrying={products.isFetching}
        onRetry={() => {
          void products.refetch();
        }}
      />
    );
  } else if (products.data.totalCount === 0) {
    content = (
      <EmptyPanel
        title={t('catalog.empty')}
        description={t('admin.products.emptyHint')}
        action={<Button onClick={openCreate}>{t('admin.products.add')}</Button>}
      />
    );
  } else if (products.data.items.length === 0) {
    content = (
      <EmptyPanel
        title={t('catalog.pageEmpty')}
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
          aria-label={t('admin.products.listLabel')}
          aria-busy={products.isPlaceholderData}
          className={cn(products.isPlaceholderData && 'opacity-60')}
        >
          <TableHeader>
            <TableRow>
              <TableHead scope="col">{t('admin.products.col.product')}</TableHead>
              <TableHead scope="col" className="text-right">
                {t('admin.products.col.price')}
              </TableHead>
              <TableHead scope="col">{t('admin.products.col.visibility')}</TableHead>
              <TableHead scope="col" className="text-right">
                {t('admin.col.actions')}
              </TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {products.data.items.map((product) => (
              <TableRow key={product.id}>
                <TableCell className="whitespace-normal">
                  <div className="flex items-center gap-3">
                    <Thumbnail product={product} />
                    <div className="flex min-w-0 flex-col">
                      <span className="font-medium">{product.name}</span>
                      <span className="text-xs text-muted-foreground">{product.categoryName}</span>
                    </div>
                  </div>
                </TableCell>
                <TableCell className="text-right tabular-nums">
                  {formatVnd(product.price, locale)}
                </TableCell>
                <TableCell>
                  <VisibilitySwitch product={product} />
                </TableCell>
                <TableCell className="text-right">
                  <div className="flex justify-end gap-1">
                    <Button
                      variant="outline"
                      size="sm"
                      aria-label={t('admin.products.editNamed', { name: product.name })}
                      onClick={() => {
                        setForm({ open: true, product });
                      }}
                    >
                      <Pencil aria-hidden="true" />
                      <span className="hidden sm:inline">{t('common.edit')}</span>
                    </Button>
                    <Button
                      variant="destructive"
                      size="sm"
                      aria-label={t('admin.products.deleteNamed', { name: product.name })}
                      onClick={() => {
                        setToDelete(product);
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
          label={t('pagination.adminProducts')}
        />
      </>
    );
  }

  return (
    <section className="flex flex-col gap-4" aria-labelledby="admin-products-heading">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h1 id="admin-products-heading" className="text-2xl font-semibold">
          {t('admin.nav.products')}
        </h1>
        <Button onClick={openCreate}>
          <Plus aria-hidden="true" />
          {t('admin.products.add')}
        </Button>
      </div>
      <p role="status" className="text-sm text-muted-foreground">
        {statusText}
      </p>
      {content}

      <ProductFormDialog
        open={form.open}
        product={form.open ? form.product : null}
        onOpenChange={(open) => {
          if (!open) setForm({ open: false });
        }}
      />
      <ConfirmDialog
        open={toDelete !== null}
        onOpenChange={(open) => {
          if (!open) setToDelete(null);
        }}
        title={t('admin.products.deleteConfirmTitle')}
        description={
          toDelete ? t('admin.products.deleteConfirmDescription', { name: toDelete.name }) : ''
        }
        confirmLabel={t('admin.products.deleteConfirm')}
        pendingLabel={t('common.deleting')}
        pending={remove.isPending}
        onConfirm={() => {
          if (toDelete) remove.mutate(toDelete);
        }}
      />
    </section>
  );
}

function Thumbnail({ product }: { product: AdminProductDto }) {
  const { t } = useT();
  if (!product.imageUrl) {
    return (
      <div
        role="img"
        aria-label={t('product.imageMissing', { name: product.name })}
        className="flex h-12 w-16 shrink-0 items-center justify-center rounded-md bg-muted text-muted-foreground"
      >
        <ImageOff aria-hidden="true" className="size-5" />
      </div>
    );
  }
  return (
    <img
      src={product.imageUrl}
      alt={t('product.imageAlt', { name: product.name })}
      width={64}
      height={48}
      loading="lazy"
      decoding="async"
      className="h-12 w-16 shrink-0 rounded-md bg-muted object-cover"
    />
  );
}

/**
 * Công tắc ẩn/hiện (204, không trả DTO). Ẩn/hiện làm đổi `version` → mutation chỉ kết thúc khi bảng đã
 * tải lại (`await invalidate`), nên nút Sửa mở sau đó luôn có `version` mới. Trong lúc chờ, công tắc
 * hiện giá trị đang gửi và bị khoá (chống bấm liên tục).
 */
function VisibilitySwitch({ product }: { product: AdminProductDto }) {
  const queryClient = useQueryClient();
  const { t } = useT();
  const toggle = useMutation({
    mutationFn: (isVisible: boolean) => setProductVisibility(product.id, { isVisible }),
    onSuccess: (_data, isVisible) => {
      toast.success(
        isVisible
          ? translate('admin.products.shown', { name: product.name })
          : translate('admin.products.hidden', { name: product.name }),
      );
    },
    onError: (error) => {
      toast.error(
        problemStatus(error) === 404
          ? translate('admin.products.gone')
          : (problemMessage(error) ?? translate('admin.products.visibilityFailed')),
      );
    },
    onSettled: () => invalidateAfterProductChange(queryClient),
  });

  const checked = toggle.isPending ? toggle.variables : product.isVisible;
  const id = `visible-${product.id}`;

  return (
    <div className="flex items-center gap-2">
      <Switch
        id={id}
        checked={checked}
        disabled={toggle.isPending}
        aria-label={t('admin.products.visibleNamed', { name: product.name })}
        onCheckedChange={(next) => {
          toggle.mutate(next);
        }}
      />
      <span className={cn('text-sm', !checked && 'text-muted-foreground')} aria-hidden="true">
        {checked ? t('admin.products.visible') : t('admin.products.hiddenState')}
      </span>
    </div>
  );
}
