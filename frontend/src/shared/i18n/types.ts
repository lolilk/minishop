import type { vi } from './messages/vi';

/** Mọi khoá dịch — lấy từ từ điển nguồn `vi` (thêm khoá ở `vi.ts` trước, TypeScript bắt `en.ts` bổ sung). */
export type MessageKey = keyof typeof vi;

/** Hình dạng một từ điển: ĐỦ mọi khoá của `vi`, giá trị là chuỗi (bản dịch không cần trùng literal). */
export type Messages = Readonly<Record<MessageKey, string>>;

/** Tên tham số `{name}` trong một chuỗi literal, vd. `'Trang {page}/{total}'` → `'page' | 'total'`. */
type Placeholders<S extends string> = S extends `${string}{${infer Name}}${infer Rest}`
  ? Name | Placeholders<Rest>
  : never;

export type ParamValue = string | number;

/** Tham số bắt buộc của khoá `K` — suy ra từ chuỗi tiếng Việt, nên thiếu/sai tên tham số là lỗi biên dịch. */
export type MessageParams<K extends MessageKey> = Record<Placeholders<(typeof vi)[K]>, ParamValue>;

/** Khoá không có `{…}` thì không nhận tham số; có thì bắt buộc truyền đủ. */
export type TranslateArgs<K extends MessageKey> = [Placeholders<(typeof vi)[K]>] extends [never]
  ? []
  : [params: MessageParams<K>];

export type Translate = <K extends MessageKey>(key: K, ...args: TranslateArgs<K>) => string;
