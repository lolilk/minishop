import { http, HttpResponse, type HttpHandler } from 'msw';
import type {
  AdminCategoryDto,
  AdminProductDto,
  CategoryDto,
  CreateCategoryRequest,
  CreateProductRequest,
  PagedResultOfAdminCategoryDto,
  PagedResultOfAdminProductDto,
  SetProductVisibilityRequest,
  UpdateCategoryRequest,
  UpdateProductRequest,
} from '@/shared/api/generated/model';

export const ADMIN_CATEGORIES_URL = '/api/v1/admin/categories';
export const ADMIN_CATEGORY_URL = '/api/v1/admin/categories/:id';
export const ADMIN_PRODUCTS_URL = '/api/v1/admin/products';
export const ADMIN_PRODUCT_URL = '/api/v1/admin/products/:id';
export const ADMIN_PRODUCT_VISIBILITY_URL = '/api/v1/admin/products/:id/visibility';
export const ADMIN_PRODUCT_IMAGE_URL = '/api/v1/admin/products/:id/image';
export const PUBLIC_CATEGORIES_URL = '/api/v1/categories';

export const CAT_AO = 'cccccccc-0000-4000-8000-000000000001';
export const CAT_QUAN = 'cccccccc-0000-4000-8000-000000000002';
export const CAT_PHU_KIEN = 'cccccccc-0000-4000-8000-000000000003';

export const P_AO_THUN = 'dddddddd-0000-4000-8000-000000000001';
export const P_AO_KHOAC = 'dddddddd-0000-4000-8000-000000000002';
export const P_QUAN_JEAN = 'dddddddd-0000-4000-8000-000000000003';

interface StoredCategory {
  id: string;
  name: string;
  /** Số SP đã xoá mềm vẫn gắn danh mục (giả lập FK Restrict của server). */
  deletedProductCount: number;
}

export interface AdminCatalogSeed {
  categories?: StoredCategory[];
  products?: AdminProductDto[];
}

/** Dữ liệu mẫu: Áo (2 SP, 1 ẩn), Quần (1 SP có ảnh), Phụ kiện (rỗng → xoá được). */
export function seedCategories(): StoredCategory[] {
  return [
    { id: CAT_AO, name: 'Áo', deletedProductCount: 0 },
    { id: CAT_QUAN, name: 'Quần', deletedProductCount: 0 },
    { id: CAT_PHU_KIEN, name: 'Phụ kiện', deletedProductCount: 0 },
  ];
}

export function seedProducts(): AdminProductDto[] {
  return [
    {
      id: P_AO_THUN,
      name: 'Áo thun',
      description: 'Cotton 100%.',
      price: 150_000,
      imageUrl: null,
      categoryId: CAT_AO,
      categoryName: 'Áo',
      isVisible: true,
      version: 10,
      createdAt: '2026-11-01T08:00:00Z',
    },
    {
      id: P_AO_KHOAC,
      name: 'Áo khoác',
      description: null,
      price: 450_000,
      imageUrl: null,
      categoryId: CAT_AO,
      categoryName: 'Áo',
      isVisible: false,
      version: 20,
      createdAt: '2026-11-02T08:00:00Z',
    },
    {
      id: P_QUAN_JEAN,
      name: 'Quần jean',
      description: 'Xanh đậm.',
      price: 250_000,
      imageUrl: '/uploads/products/quan-jean.png',
      categoryId: CAT_QUAN,
      categoryName: 'Quần',
      isVisible: true,
      version: 30,
      createdAt: '2026-11-03T08:00:00Z',
    },
  ];
}

export interface RecordedRequest {
  method: string;
  path: string;
  search: string;
  /** Body JSON, hoặc với upload: `{ file: { name, size, type } }`. */
  body: unknown;
}

export interface UploadedFilePart {
  name: string;
  type: string;
  size: number;
}

/**
 * Đọc một part file trong body multipart/form-data. Tự parse vì `request.formData()` của undici không
 * đọc được body do XHR của jsdom mã hoá (File của jsdom ≠ File của Node). Chỉ đủ cho test: lấy tên file,
 * Content-Type và số byte của part có `name="<field>"`.
 */
function parseMultipartFile(
  contentType: string,
  body: ArrayBuffer,
  field: string,
): UploadedFilePart | null {
  const boundary = /boundary=(?:"([^"]+)"|([^;]+))/i.exec(contentType);
  const marker = boundary?.[1] ?? boundary?.[2];
  if (!marker) return null;
  const text = new TextDecoder('latin1').decode(body); // 1 byte = 1 ký tự → đếm được số byte
  for (const part of text.split(`--${marker}`)) {
    const headerEnd = part.indexOf('\r\n\r\n');
    if (headerEnd < 0) continue;
    const headers = part.slice(0, headerEnd);
    if (!new RegExp(`name="${field}"`).test(headers)) continue;
    const filename = /filename="([^"]*)"/.exec(headers)?.[1];
    if (filename === undefined) return null;
    const type = /content-type:\s*([^\r\n]+)/i.exec(headers)?.[1]?.trim() ?? '';
    const content = part.slice(headerEnd + 4, part.endsWith('\r\n') ? -2 : undefined);
    return {
      name: new TextDecoder().decode(Uint8Array.from(filename, (c) => c.charCodeAt(0))),
      type,
      size: content.length,
    };
  }
  return null;
}

function validation(errors: Record<string, string[]>) {
  return HttpResponse.json(
    { title: 'Dữ liệu không hợp lệ', status: 400, errors },
    { status: 400, headers: { 'Content-Type': 'application/problem+json' } },
  );
}

function conflict(title: string, code: string, detail?: string) {
  return HttpResponse.json(
    { title, status: 409, detail, code },
    { status: 409, headers: { 'Content-Type': 'application/problem+json' } },
  );
}

function notFound() {
  return HttpResponse.json(
    { title: 'Không tìm thấy', status: 404 },
    { status: 404, headers: { 'Content-Type': 'application/problem+json' } },
  );
}

function paged<T>(items: T[], url: URL, defaultSize: number) {
  const page = Number(url.searchParams.get('page') ?? '1');
  const pageSize = Number(url.searchParams.get('pageSize') ?? String(defaultSize));
  return {
    items: items.slice((page - 1) * pageSize, page * pageSize),
    page,
    pageSize,
    totalCount: items.length,
    totalPages: Math.ceil(items.length / pageSize),
  };
}

/**
 * API quản trị danh mục + sản phẩm giả trong bộ nhớ, hành xử như server T3.3/T3.4: trùng tên danh mục
 * (không phân biệt hoa thường) → 409 `category.name_conflict`; xoá danh mục còn SP → 409
 * `category.has_products`; sửa SP với `version` cũ → 409 `concurrency_conflict`; mọi lần ghi SP (sửa,
 * ẩn/hiện, ảnh) tăng `version`; upload nhận field `file` (multipart).
 */
export function adminCatalogApi(seed: AdminCatalogSeed = {}) {
  const categories = seed.categories ?? seedCategories();
  const products = seed.products ?? seedProducts();
  const requests: RecordedRequest[] = [];
  let sequence = 0;
  let clock = 0;

  const record = (request: Request, body: unknown) => {
    const url = new URL(request.url);
    requests.push({ method: request.method, path: url.pathname, search: url.search, body });
  };

  const categoryName = (id: string) => categories.find((c) => c.id === id)?.name;
  const toAdminCategory = (c: StoredCategory): AdminCategoryDto => ({
    id: c.id,
    name: c.name,
    productCount: products.filter((p) => p.categoryId === c.id).length,
    deletedProductCount: c.deletedProductCount,
    createdAt: '2026-11-01T00:00:00Z',
  });
  const nameTaken = (name: string, exceptId?: string) =>
    categories.some(
      (c) => c.id !== exceptId && c.name.toLocaleLowerCase('vi') === name.toLocaleLowerCase('vi'),
    );
  const nextVersion = () => {
    clock += 1;
    return 1000 + clock;
  };

  const handlers: HttpHandler[] = [
    http.get(PUBLIC_CATEGORIES_URL, ({ request }) => {
      record(request, undefined);
      const body: CategoryDto[] = categories.map((c) => ({ id: c.id, name: c.name }));
      return HttpResponse.json(body);
    }),

    // ---------- Danh mục ----------
    http.get(ADMIN_CATEGORIES_URL, ({ request }) => {
      record(request, undefined);
      const sorted = [...categories].sort((a, b) => a.name.localeCompare(b.name, 'vi'));
      const body: PagedResultOfAdminCategoryDto = paged(
        sorted.map(toAdminCategory),
        new URL(request.url),
        20,
      );
      return HttpResponse.json(body);
    }),
    http.post(ADMIN_CATEGORIES_URL, async ({ request }) => {
      const body = (await request.json()) as CreateCategoryRequest;
      record(request, body);
      const name = body.name.trim();
      if (name === '') return validation({ name: ['Vui lòng nhập tên danh mục.'] });
      if (nameTaken(name)) {
        return conflict(
          'Vi phạm quy tắc nghiệp vụ',
          'category.name_conflict',
          `Danh mục "${name}" đã tồn tại (tên danh mục không phân biệt hoa thường).`,
        );
      }
      sequence += 1;
      const created: StoredCategory = {
        id: `cccccccc-0000-4000-9000-${String(sequence).padStart(12, '0')}`,
        name,
        deletedProductCount: 0,
      };
      categories.push(created);
      return HttpResponse.json(toAdminCategory(created), { status: 201 });
    }),
    http.put(ADMIN_CATEGORY_URL, async ({ request, params }) => {
      const body = (await request.json()) as UpdateCategoryRequest;
      record(request, body);
      const category = categories.find((c) => c.id === params.id);
      if (!category) return notFound();
      const name = body.name.trim();
      if (nameTaken(name, category.id)) {
        return conflict(
          'Vi phạm quy tắc nghiệp vụ',
          'category.name_conflict',
          `Danh mục "${name}" đã tồn tại (tên danh mục không phân biệt hoa thường).`,
        );
      }
      category.name = name;
      for (const p of products) if (p.categoryId === category.id) p.categoryName = name;
      return new HttpResponse(null, { status: 204 });
    }),
    http.delete(ADMIN_CATEGORY_URL, ({ request, params }) => {
      record(request, undefined);
      const index = categories.findIndex((c) => c.id === params.id);
      const category = categories[index];
      if (!category) return notFound();
      const active = products.filter((p) => p.categoryId === category.id).length;
      if (active + category.deletedProductCount > 0) {
        return conflict(
          'Vi phạm quy tắc nghiệp vụ',
          'category.has_products',
          `Không thể xoá: danh mục còn ${String(active)} sản phẩm. Hãy chuyển hoặc xoá các sản phẩm này trước.`,
        );
      }
      categories.splice(index, 1);
      return new HttpResponse(null, { status: 204 });
    }),

    // ---------- Sản phẩm ----------
    http.get(ADMIN_PRODUCTS_URL, ({ request }) => {
      record(request, undefined);
      const newestFirst = [...products].sort((a, b) => b.createdAt.localeCompare(a.createdAt));
      const body: PagedResultOfAdminProductDto = paged(newestFirst, new URL(request.url), 20);
      return HttpResponse.json(body);
    }),
    http.get(ADMIN_PRODUCT_URL, ({ request, params }) => {
      record(request, undefined);
      const product = products.find((p) => p.id === params.id);
      return product ? HttpResponse.json(product) : notFound();
    }),
    http.post(ADMIN_PRODUCTS_URL, async ({ request }) => {
      const body = (await request.json()) as CreateProductRequest;
      record(request, body);
      const category = categoryName(body.categoryId);
      if (category === undefined) {
        return validation({ categoryId: ['Danh mục không tồn tại.'] });
      }
      sequence += 1;
      const created: AdminProductDto = {
        id: `dddddddd-0000-4000-9000-${String(sequence).padStart(12, '0')}`,
        name: body.name.trim(),
        description: body.description ?? null,
        price: body.price,
        imageUrl: null,
        categoryId: body.categoryId,
        categoryName: category,
        isVisible: body.isVisible ?? true,
        version: nextVersion(),
        createdAt: `2026-11-10T00:00:${String(sequence).padStart(2, '0')}Z`,
      };
      products.push(created);
      return HttpResponse.json(created, { status: 201 });
    }),
    http.put(ADMIN_PRODUCT_URL, async ({ request, params }) => {
      const body = (await request.json()) as UpdateProductRequest;
      record(request, body);
      const product = products.find((p) => p.id === params.id);
      if (!product) return notFound();
      if (body.version !== product.version) {
        return conflict(
          'Dữ liệu đã bị người khác thay đổi, vui lòng tải lại',
          'concurrency_conflict',
        );
      }
      const category = categoryName(body.categoryId);
      if (category === undefined) return validation({ categoryId: ['Danh mục không tồn tại.'] });
      Object.assign(product, {
        name: body.name.trim(),
        description: body.description ?? null,
        price: body.price,
        categoryId: body.categoryId,
        categoryName: category,
        version: nextVersion(),
        updatedAt: '2026-11-11T00:00:00Z',
      });
      return HttpResponse.json(product);
    }),
    http.post(ADMIN_PRODUCT_VISIBILITY_URL, async ({ request, params }) => {
      const body = (await request.json()) as SetProductVisibilityRequest;
      record(request, body);
      const product = products.find((p) => p.id === params.id);
      if (!product) return notFound();
      product.isVisible = body.isVisible;
      product.version = nextVersion();
      return new HttpResponse(null, { status: 204 });
    }),
    http.post(ADMIN_PRODUCT_IMAGE_URL, async ({ request, params }) => {
      const contentType = request.headers.get('content-type') ?? '';
      const file = parseMultipartFile(contentType, await request.arrayBuffer(), 'file');
      record(request, { contentType, file });
      const product = products.find((p) => p.id === params.id);
      if (!product) return notFound();
      if (!file) return validation({ file: ['Vui lòng chọn ảnh.'] });
      product.imageUrl = `/uploads/products/${product.id}.png`;
      product.version = nextVersion();
      return HttpResponse.json(product);
    }),
    http.delete(ADMIN_PRODUCT_URL, ({ request, params }) => {
      record(request, undefined);
      const index = products.findIndex((p) => p.id === params.id);
      const product = products[index];
      if (!product) return notFound();
      products.splice(index, 1);
      const category = categories.find((c) => c.id === product.categoryId);
      if (category) category.deletedProductCount += 1;
      return new HttpResponse(null, { status: 204 });
    }),
  ];

  return {
    handlers,
    categories,
    products,
    requests,
    /** Các request khớp method + đường dẫn (vd. `('POST', '/api/v1/admin/products')`). */
    find: (method: string, path: string) =>
      requests.filter((r) => r.method === method && r.path === path),
  };
}

export type AdminCatalogApi = ReturnType<typeof adminCatalogApi>;
