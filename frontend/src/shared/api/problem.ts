import axios from 'axios';
import type { FieldPath, FieldValues, UseFormSetError } from 'react-hook-form';
import type { HttpValidationProblemDetails, ProblemDetails } from '@/shared/api/generated/model';

/** Body lỗi RFC 9457 mà API trả về (có thể kèm `errors` theo field khi 400). */
export type ApiProblem = ProblemDetails | HttpValidationProblemDetails;

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

/** HTTP status của lỗi từ API (undefined khi lỗi mạng / không phải lỗi axios). */
export function problemStatus(error: unknown): number | undefined {
  return axios.isAxiosError(error) ? error.response?.status : undefined;
}

/** Mã lỗi máy đọc được trong ProblemDetails (vd. `auth.invalid_credentials`). */
export function problemCode(error: unknown): string | undefined {
  if (!axios.isAxiosError(error)) return undefined;
  const data: unknown = error.response?.data;
  return isRecord(data) && typeof data.code === 'string' ? data.code : undefined;
}

/** Số giây phải chờ theo header `Retry-After` của 429 (chỉ hỗ trợ dạng số giây). */
export function retryAfterSeconds(error: unknown): number | undefined {
  if (!axios.isAxiosError(error)) return undefined;
  const raw: unknown = error.response?.headers['retry-after'];
  if (typeof raw !== 'string' && typeof raw !== 'number') return undefined;
  const seconds = Number(raw);
  return Number.isFinite(seconds) && seconds > 0 ? Math.ceil(seconds) : undefined;
}

/**
 * Thông điệp hiển thị được cho người dùng của một ProblemDetails: `detail` (lỗi nghiệp vụ 409 mang câu
 * tiếng Việt cụ thể, vd. "Không thể xoá: danh mục còn 3 sản phẩm…") rồi tới `title`. Không có → undefined
 * (lỗi mạng, 5xx không body…) để caller dùng câu mặc định — không bao giờ trả `error.message` thô.
 */
export function problemMessage(error: unknown): string | undefined {
  if (!axios.isAxiosError(error)) return undefined;
  const data: unknown = error.response?.data;
  if (!isRecord(data)) return undefined;
  for (const value of [data.detail, data.title]) {
    if (typeof value === 'string' && value.trim() !== '') return value;
  }
  return undefined;
}

/**
 * Lấy `errors` (field → danh sách thông báo) từ 400 ValidationProblemDetails. Dùng cho ô không do
 * React Hook Form quản lý (vd. ô chọn ảnh, lỗi `errors.file`); ô trong form thì dùng `applyProblemToForm`.
 */
export function validationErrors(error: unknown): Record<string, string[]> | undefined {
  if (!axios.isAxiosError(error) || error.response?.status !== 400) return undefined;
  const data: unknown = error.response.data;
  if (!isRecord(data) || !isRecord(data.errors)) return undefined;
  const result: Record<string, string[]> = {};
  for (const [key, value] of Object.entries(data.errors)) {
    if (Array.isArray(value)) {
      const messages = value.filter((m): m is string => typeof m === 'string');
      if (messages.length > 0) result[key] = messages;
    }
  }
  return result;
}

/**
 * Đổ lỗi 400 (ValidationProblemDetails) từ server vào đúng ô của React Hook Form.
 *
 * - `fields` liệt kê tên ô theo **thứ tự trên form**: ô lỗi đầu tiên theo thứ tự này được focus.
 * - Key `errors` của server là camelCase, khớp tên ô; so khớp không phân biệt hoa thường để an toàn.
 * - Lỗi của key không có ô tương ứng → `root.server` (hiển thị ở đầu form).
 *
 * Trả `true` nếu đã xử lý (là lỗi 400 có `errors`), `false` để caller tự xử lý các lỗi khác.
 */
export function applyProblemToForm<T extends FieldValues>(
  error: unknown,
  setError: UseFormSetError<T>,
  fields: readonly FieldPath<T>[],
): boolean {
  const errors = validationErrors(error);
  if (!errors || Object.keys(errors).length === 0) return false;

  const byLowerKey = new Map(Object.entries(errors).map(([k, v]) => [k.toLowerCase(), v]));
  let focused = false;
  for (const field of fields) {
    const messages = byLowerKey.get(field.toLowerCase());
    if (!messages) continue;
    byLowerKey.delete(field.toLowerCase());
    setError(field, { type: 'server', message: messages[0] }, { shouldFocus: !focused });
    focused = true;
  }

  const rest = [...byLowerKey.values()].flat();
  if (rest.length > 0) {
    setError('root.server', { type: 'server', message: rest.join(' ') });
  }
  return true;
}
