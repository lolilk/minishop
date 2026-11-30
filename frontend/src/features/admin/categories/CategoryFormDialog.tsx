import { useReturnFocus } from '@/features/admin/components/use-return-focus';
import { zodResolver } from '@hookform/resolvers/zod';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useForm } from 'react-hook-form';
import { toast } from 'sonner';
import { invalidateAfterCategoryChange } from '@/features/admin/invalidate';
import { categorySchema, type CategoryFormValues } from '@/features/admin/categories/schemas';
import { createCategory, updateCategory } from '@/shared/api/generated';
import type { AdminCategoryDto } from '@/shared/api/generated/model';
import {
  applyProblemToForm,
  problemCode,
  problemMessage,
  problemStatus,
} from '@/shared/api/problem';
import { TextField } from '@/shared/components/text-field';
import { Button } from '@/shared/components/ui/button';
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/shared/components/ui/dialog';
import { translate, useT } from '@/shared/i18n';

const FIELDS = ['name'] as const;

interface CategoryFormDialogProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  /** null → tạo mới; có giá trị → đổi tên danh mục này. */
  category: AdminCategoryDto | null;
}

/** Dialog tạo / đổi tên danh mục (F15). Nội dung unmount khi đóng → mỗi lần mở là form mới. */
export function CategoryFormDialog({ open, onOpenChange, category }: CategoryFormDialogProps) {
  const returnFocus = useReturnFocus();
  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent {...returnFocus}>
        <CategoryForm
          key={category?.id ?? 'new'}
          category={category}
          onDone={() => {
            onOpenChange(false);
          }}
        />
      </DialogContent>
    </Dialog>
  );
}

interface CategoryFormProps {
  category: AdminCategoryDto | null;
  onDone: () => void;
}

function CategoryForm({ category, onDone }: CategoryFormProps) {
  const queryClient = useQueryClient();
  const { t } = useT();
  const {
    register,
    handleSubmit,
    setError,
    formState: { errors },
  } = useForm<CategoryFormValues>({
    resolver: zodResolver(categorySchema),
    defaultValues: { name: category?.name ?? '' },
  });

  const save = useMutation({
    mutationFn: async ({ name }: CategoryFormValues) => {
      if (category) await updateCategory(category.id, { name });
      else await createCategory({ name });
      return name;
    },
    onSuccess: async (name) => {
      toast.success(
        category
          ? translate('admin.categories.renamed', { name })
          : translate('admin.categories.created', { name }),
      );
      onDone();
      await invalidateAfterCategoryChange(queryClient);
    },
    onError: async (error) => {
      if (applyProblemToForm(error, setError, FIELDS)) return;
      if (problemCode(error) === 'category.name_conflict') {
        // Trùng tên là lỗi của chính ô "Tên" → hiện dưới ô, không toast.
        setError(
          'name',
          {
            type: 'server',
            message: problemMessage(error) ?? translate('admin.categories.nameConflict'),
          },
          { shouldFocus: true },
        );
        return;
      }
      if (problemStatus(error) === 404) {
        toast.error(translate('admin.categories.gone'));
        onDone();
        await invalidateAfterCategoryChange(queryClient);
        return;
      }
      setError('root.server', {
        type: 'server',
        message:
          problemStatus(error) === 409
            ? (problemMessage(error) ?? translate('admin.error.conflict'))
            : translate('admin.categories.saveFailed'),
      });
    },
  });

  const onSubmit = handleSubmit((values) => {
    save.mutate(values);
  });
  const formError = errors.root?.server?.message;

  return (
    <form noValidate onSubmit={(e) => void onSubmit(e)} className="flex flex-col gap-4">
      <DialogHeader>
        <DialogTitle>
          {category ? t('admin.categories.rename') : t('admin.categories.add')}
        </DialogTitle>
        <DialogDescription>{t('admin.categories.formHint')}</DialogDescription>
      </DialogHeader>
      {formError && (
        <p
          role="alert"
          className="rounded-md border border-destructive/40 px-3 py-2 text-sm text-destructive"
        >
          {formError}
        </p>
      )}
      <TextField
        id="category-name"
        label={t('admin.categories.name')}
        autoComplete="off"
        error={errors.name?.message}
        {...register('name')}
      />
      <DialogFooter>
        <Button type="button" variant="outline" disabled={save.isPending} onClick={onDone}>
          {t('common.cancel')}
        </Button>
        <Button type="submit" disabled={save.isPending}>
          {save.isPending ? t('common.saving') : t('common.save')}
        </Button>
      </DialogFooter>
    </form>
  );
}
