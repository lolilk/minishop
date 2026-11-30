import { useReturnFocus } from '@/features/admin/components/use-return-focus';
import { zodResolver } from '@hookform/resolvers/zod';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useLayoutEffect, useRef, useState } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { Link } from 'react-router';
import { toast } from 'sonner';
import { describedBy } from '@/features/admin/components/aria';
import { FieldError } from '@/features/admin/components/FieldError';
import { invalidateAfterProductChange } from '@/features/admin/invalidate';
import { ImageUpload } from '@/features/admin/products/ImageUpload';
import {
  adminProductDetailQueryOptions,
  storeAdminProduct,
} from '@/features/admin/products/queries';
import {
  parsePrice,
  PRODUCT_DESCRIPTION_MAX_LENGTH,
  productSchema,
  type ProductFormInput,
  type ProductFormOutput,
} from '@/features/admin/products/schemas';
import { categoriesQueryOptions } from '@/features/catalog';
import { createProduct, updateProduct, uploadProductImage } from '@/shared/api/generated';
import type { AdminProductDto } from '@/shared/api/generated/model';
import {
  applyProblemToForm,
  problemMessage,
  problemStatus,
  validationErrors,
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
import { Label } from '@/shared/components/ui/label';
import { Textarea } from '@/shared/components/ui/textarea';
import { translate, useT } from '@/shared/i18n';
import { formatVnd } from '@/shared/lib/format';

/** Thứ tự ô trên form — lỗi 400 của server focus vào ô lỗi đầu tiên theo thứ tự này. */
const FIELDS = ['name', 'description', 'price', 'categoryId'] as const;

const selectClass =
  'h-10 w-full rounded-lg border border-input bg-background px-2.5 text-sm transition-colors outline-none focus-visible:border-ring focus-visible:ring-3 focus-visible:ring-ring/50 disabled:cursor-not-allowed disabled:opacity-50 aria-invalid:border-destructive aria-invalid:ring-3 aria-invalid:ring-destructive/20';

const IMAGE_INPUT_ID = 'product-image';

function toFormValues(product: AdminProductDto | null): ProductFormInput {
  return {
    name: product?.name ?? '',
    description: product?.description ?? '',
    price: product ? String(product.price) : '',
    categoryId: product?.categoryId ?? '',
    isVisible: product?.isVisible ?? true,
  };
}

interface ProductFormDialogProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  /** null → thêm mới; có giá trị → sửa sản phẩm này (giữ `version` để chống ghi đè). */
  product: AdminProductDto | null;
}

/** Dialog thêm / sửa sản phẩm (F16): thông tin + ảnh. Nội dung unmount khi đóng → mỗi lần mở là form mới. */
export function ProductFormDialog({ open, onOpenChange, product }: ProductFormDialogProps) {
  const returnFocus = useReturnFocus();
  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className="max-h-[90svh] overflow-y-auto sm:max-w-lg" {...returnFocus}>
        <ProductForm
          key={product?.id ?? 'new'}
          product={product}
          onDone={() => {
            onOpenChange(false);
          }}
        />
      </DialogContent>
    </Dialog>
  );
}

interface ProductFormProps {
  product: AdminProductDto | null;
  onDone: () => void;
}

interface SaveVariables {
  values: ProductFormOutput;
  /** Bản server mới nhất trong form (null = chưa tạo). */
  target: AdminProductDto | null;
}

function ProductForm({ product, onDone }: ProductFormProps) {
  const queryClient = useQueryClient();
  const categories = useQuery(categoriesQueryOptions());
  const { t, locale } = useT();

  /** Bản server mới nhất mà form đang sửa — nguồn của `version` gửi kèm PUT. */
  const [current, setCurrent] = useState<AdminProductDto | null>(product);
  const [file, setFile] = useState<File | null>(null);
  const [fileError, setFileError] = useState<string | undefined>(undefined);
  const [notice, setNotice] = useState<string | undefined>(undefined);
  const [reloading, setReloading] = useState(false);
  // Yêu cầu focus ô ảnh sau lỗi upload. Không gọi .focus() ngay trong catch: lúc đó input còn `disabled={busy}`
  // (mutation chưa hết pending) nên trình duyệt bỏ qua lệnh focus. Effect bên dưới focus khi form hết busy.
  // Mỗi lỗi upload tăng nonce (setState trong event handler); effect so với nonce đã xử lý (ref, chỉ dùng
  // trong effect) để focus đúng 1 lần cho mỗi lỗi.
  const [focusImageNonce, setFocusImageNonce] = useState(0);
  const focusedImageNonce = useRef(0);

  const {
    register,
    handleSubmit,
    setError,
    reset,
    control,
    formState: { errors, isDirty },
  } = useForm<ProductFormInput, unknown, ProductFormOutput>({
    resolver: zodResolver(productSchema),
    defaultValues: toFormValues(product),
  });
  const watchedName = useWatch({ control, name: 'name' });
  const watchedPrice = useWatch({ control, name: 'price' });

  const save = useMutation({
    mutationFn: ({ values, target }: SaveVariables) => {
      const body = {
        name: values.name,
        description: values.description === '' ? null : values.description,
        price: values.price,
        categoryId: values.categoryId,
      };
      return target
        ? updateProduct(target.id, { ...body, version: target.version })
        : createProduct({ ...body, isVisible: values.isVisible });
    },
  });
  const upload = useMutation({
    mutationFn: ({ id, image }: { id: string; image: File }) =>
      uploadProductImage(id, { file: image }),
  });

  /** Ghi nhận bản server mới (version mới) vào form và cache. */
  const accept = (saved: AdminProductDto) => {
    setCurrent(saved);
    storeAdminProduct(queryClient, saved);
  };

  const gone = async () => {
    toast.error(translate('admin.products.gone'));
    onDone();
    await invalidateAfterProductChange(queryClient);
  };

  /** 409 concurrency: báo bằng toast, tải lại bản mới nhất vào form (không ghi đè thay đổi của người khác). */
  const reloadAfterConflict = async (id: string, error: unknown) => {
    toast.error(problemMessage(error) ?? translate('admin.products.conflict'));
    setReloading(true);
    try {
      const fresh = await queryClient.query(adminProductDetailQueryOptions(id));
      accept(fresh);
      reset(toFormValues(fresh));
      setNotice(translate('admin.products.reloadedNotice'));
    } catch (reloadError) {
      if (problemStatus(reloadError) === 404) {
        await gone();
        return;
      }
      setError('root.server', {
        type: 'server',
        message: translate('admin.products.reloadFailed'),
      });
    } finally {
      setReloading(false);
    }
    await invalidateAfterProductChange(queryClient);
  };

  const handleSaveError = async (error: unknown, target: AdminProductDto | null) => {
    if (applyProblemToForm(error, setError, FIELDS)) return;
    const status = problemStatus(error);
    if (target && status === 409) {
      await reloadAfterConflict(target.id, error);
      return;
    }
    if (target && status === 404) {
      await gone();
      return;
    }
    setError('root.server', {
      type: 'server',
      message:
        status === 409
          ? (problemMessage(error) ?? translate('admin.products.saveConflict'))
          : translate('admin.products.saveFailed'),
    });
  };

  const uploadErrorMessage = (error: unknown): string => {
    const status = problemStatus(error);
    if (status === 400) {
      return (
        validationErrors(error)?.file?.[0] ??
        problemMessage(error) ??
        translate('admin.image.invalid')
      );
    }
    if (status === 413) return translate('admin.image.tooLarge');
    return translate('admin.image.uploadFailed');
  };

  const onSubmit = handleSubmit(async (values) => {
    setNotice(undefined);
    const isNew = current === null;
    if (!isNew && !isDirty && file === null) {
      onDone(); // không có gì để lưu
      return;
    }

    let saved = current;
    let savedNow = false;
    if (saved === null || isDirty) {
      try {
        saved = await save.mutateAsync({ values, target: saved });
      } catch (error) {
        await handleSaveError(error, saved);
        return;
      }
      accept(saved);
      reset(toFormValues(saved)); // giá trị đã lưu thành mốc mới: lần Lưu sau chỉ gửi phần còn thiếu
      savedNow = true;
    }

    if (file !== null) {
      try {
        saved = await upload.mutateAsync({ id: saved.id, image: file });
      } catch (error) {
        if (problemStatus(error) === 404) {
          await gone();
          return;
        }
        setFileError(uploadErrorMessage(error));
        setFocusImageNonce((n) => n + 1); // đưa người dùng tới ô lỗi (khi input hết disabled)
        if (savedNow) {
          setNotice(
            isNew
              ? translate('admin.products.createdNoImage', { name: saved.name })
              : translate('admin.products.savedNoImage'),
          );
          await invalidateAfterProductChange(queryClient);
        }
        return;
      }
      accept(saved);
    }

    // SP tạo trong chính dialog này (kể cả khi lần đầu tải ảnh lỗi) vẫn báo "Đã thêm".
    toast.success(
      product === null
        ? translate('admin.products.created', { name: saved.name })
        : translate('admin.products.saved', { name: saved.name }),
    );
    onDone();
    await invalidateAfterProductChange(queryClient);
  });

  const busy = save.isPending || upload.isPending || reloading;

  // Layout effect: focus ngay trong lần commit input hết disabled (trước khi trình duyệt vẽ), dù isPending
  // tắt trước hay sau khi catch chạy.
  useLayoutEffect(() => {
    if (busy || focusImageNonce === focusedImageNonce.current) return;
    focusedImageNonce.current = focusImageNonce;
    document.getElementById(IMAGE_INPUT_ID)?.focus();
  }, [busy, focusImageNonce]);
  let submitLabel = t('common.save');
  if (save.isPending) submitLabel = t('common.saving');
  else if (upload.isPending) submitLabel = t('admin.image.uploading');
  else if (reloading) submitLabel = t('admin.products.reloading');

  // Khi sửa: có sẵn option của danh mục hiện tại ngay từ đầu (danh mục public chưa tải xong thì select
  // vẫn hiện đúng giá trị, không bị RHF gán vào select chưa có option).
  const categoryOptions = [...(categories.data ?? [])];
  if (current && !categoryOptions.some((c) => c.id === current.categoryId)) {
    categoryOptions.unshift({ id: current.categoryId, name: current.categoryName });
  }

  const formError = errors.root?.server?.message;
  const pricePreview = parsePrice(watchedPrice);
  const categoryError = errors.categoryId?.message;
  const descriptionError = errors.description?.message;

  return (
    <form noValidate onSubmit={(e) => void onSubmit(e)} className="flex flex-col gap-4">
      <DialogHeader>
        <DialogTitle>{current ? t('admin.products.edit') : t('admin.products.add')}</DialogTitle>
        <DialogDescription>
          {current ? t('admin.products.editHint') : t('admin.products.createHint')}
        </DialogDescription>
      </DialogHeader>

      {notice && (
        <p role="status" className="rounded-md border px-3 py-2 text-sm">
          {notice}
        </p>
      )}
      {formError && (
        <p
          role="alert"
          className="rounded-md border border-destructive/40 px-3 py-2 text-sm text-destructive"
        >
          {formError}
        </p>
      )}

      <TextField
        id="product-name"
        label={t('admin.products.name')}
        autoComplete="off"
        error={errors.name?.message}
        {...register('name')}
      />

      <div className="flex flex-col gap-1.5">
        <Label htmlFor="product-description">{t('admin.products.description')}</Label>
        <Textarea
          id="product-description"
          rows={4}
          aria-invalid={descriptionError ? true : undefined}
          aria-describedby={describedBy(
            'product-description-hint',
            descriptionError && 'product-description-error',
          )}
          {...register('description')}
        />
        <p id="product-description-hint" className="text-xs text-muted-foreground">
          {t('admin.products.descriptionHint', { max: PRODUCT_DESCRIPTION_MAX_LENGTH })}
        </p>
        <FieldError id="product-description-error" message={descriptionError} />
      </div>

      <TextField
        id="product-price"
        label={t('admin.products.price')}
        inputMode="numeric"
        autoComplete="off"
        hint={
          pricePreview !== undefined && pricePreview > 0
            ? t('admin.products.pricePreview', { amount: formatVnd(pricePreview, locale) })
            : t('admin.products.priceHint')
        }
        error={errors.price?.message}
        {...register('price')}
      />

      <div className="flex flex-col gap-1.5">
        <Label htmlFor="product-category">{t('catalog.category')}</Label>
        <select
          id="product-category"
          className={selectClass}
          disabled={categories.isPending || categories.isError}
          aria-invalid={categoryError ? true : undefined}
          aria-describedby={describedBy(categoryError && 'product-category-error')}
          {...register('categoryId')}
        >
          <option value="">
            {categories.isPending
              ? t('admin.categories.loading')
              : t('admin.products.chooseCategory')}
          </option>
          {categoryOptions.map((category) => (
            <option key={category.id} value={category.id}>
              {category.name}
            </option>
          ))}
        </select>
        {categories.isError && (
          <p className="flex items-center gap-2 text-sm text-destructive">
            {t('catalog.categoriesError')}
            <Button
              type="button"
              variant="outline"
              size="sm"
              onClick={() => {
                void categories.refetch();
              }}
            >
              {t('common.retry')}
            </Button>
          </p>
        )}
        {categories.data?.length === 0 && (
          <p className="text-sm text-muted-foreground">
            {t('admin.products.noCategories')}{' '}
            <Link to="/admin/categories" className="text-primary underline underline-offset-4">
              {t('admin.products.createCategoryFirst')}
            </Link>
          </p>
        )}
        <FieldError id="product-category-error" message={categoryError} />
      </div>

      {!current && (
        <div className="flex items-center gap-2">
          <input
            id="product-visible"
            type="checkbox"
            className="size-4 accent-primary"
            {...register('isVisible')}
          />
          <Label htmlFor="product-visible">{t('admin.products.visibleNow')}</Label>
        </div>
      )}

      <ImageUpload
        id={IMAGE_INPUT_ID}
        productName={watchedName.trim() || (current?.name ?? '')}
        currentImageUrl={current?.imageUrl}
        error={fileError}
        disabled={busy}
        onFileChange={setFile}
        onErrorChange={setFileError}
      />

      <DialogFooter>
        <Button type="button" variant="outline" disabled={busy} onClick={onDone}>
          {current && !product ? t('common.close') : t('common.cancel')}
        </Button>
        <Button type="submit" disabled={busy}>
          {submitLabel}
        </Button>
      </DialogFooter>
    </form>
  );
}
