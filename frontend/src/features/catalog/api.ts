export interface ProductDto {
  id: string;
  name: string;
  price: number;
}

export interface PagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  total: number;
}

export async function fetchProducts(search: string): Promise<PagedResult<ProductDto>> {
  const response = await fetch(`/api/v1/products?search=${encodeURIComponent(search)}`);
  if (!response.ok) throw new Error(`API lỗi ${String(response.status)}`);
  return (await response.json()) as PagedResult<ProductDto>;
}

const vnd = new Intl.NumberFormat('vi-VN', { style: 'currency', currency: 'VND' });
export const formatVnd = (value: number): string => vnd.format(value);
